Shader "DungeonStory/World/LayeredCharacter"
{
    Properties
    {
        _MainTex ("Atlas", 2D) = "white" {}
        [HideInInspector] _ItemGeometry ("Item clipping vertex stream", Float) = 0
        [HideInInspector] _CharacterGeometry ("Character vertex streams", Float) = 0
        _Silhouette ("Silhouette", Float) = 0
        _HostileOutlineColor ("Hostile outline", Color) = (0.40, 0.13, 0.11, 1)
        _VisitorOutlineColor ("Visitor outline", Color) = (0.28, 0.53, 0.76, 1)
        _GarmentWetness ("Garment water film", 2D) = "black" {}
        _WetMap ("Wet appearance", 2D) = "black" {}
        _HasWetMap ("Wet appearance enabled", Float) = 0
        _LiquidMap ("Liquid body mask and thickness", 2D) = "black" {}
        _DigestionMeals ("Consumed meal appearance data", 2D) = "black" {}
        _SurfaceMap ("Composited edge and metal", 2D) = "black" {}
        _HasSurfaceMap ("Authored surface map", Float) = 0
        _SurfaceLighting ("Surface lighting", Float) = 0
        [HideInInspector] _UnlitArtwork ("Self lit artwork", Float) = 0
        [HideInInspector] _WallSurface ("Boundary surface", Float) = 0
        [HideInInspector] _LightCellOffsetY ("Authored cutaway light offset", Float) = 0
        [HideInInspector] _WallHalfWidth ("Boundary half width in cells", Float) = 0
    }
    SubShader
    {
        Tags { "Queue"="Geometry+21" "RenderType"="TransparentCutout" }
        Pass
        {
            Cull Off ZWrite On
            Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_local_fragment _ DUNGEON_FACILITY_FRAME
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"
            #include "DungeonLighting.hlsl"
            #include "DungeonGiAndStains.hlsl"
            float _HasWetMap, _CharacterGeometry, _ItemGeometry;
            float _CharacterWetTime;
            float _CharacterLiquidTime;
            float4 _GarmentWetness_TexelSize;
            TEXTURE2D(_GarmentWetness); SAMPLER(sampler_GarmentWetness);
            float4 _HostileOutlineColor, _VisitorOutlineColor;
            float _Silhouette, _HasSurfaceMap, _SurfaceLighting, _WallSurface, _WallHalfWidth, _UnlitArtwork;
            float4 _MainTex_TexelSize;
            float4 _DungeonSurfaceParams, _DungeonSurfaceMoon, _DungeonSurfaceWarm;
            float4 _DungeonSurfaceSun;
            float _DungeonSurfaceTime;
            float _DungeonActorLightLift, _LightCellOffsetY;
            TEXTURE2D(_WetMap); SAMPLER(sampler_WetMap);
            TEXTURE2D(_LiquidMap); SAMPLER(sampler_LiquidMap);
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_SurfaceMap); SAMPLER(sampler_SurfaceMap);
            struct Input { float4 position : POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; float4 clipDistance : TEXCOORD1; float4 wetness : TEXCOORD2; float4 liquidMotion : TEXCOORD3; float4 digestionRegion : TEXCOORD4; float4 swimData : TEXCOORD5; float3 swimRange : TEXCOORD6; float4 affiliationOutline : TEXCOORD7; };
            struct Output { float4 position : SV_POSITION; float2 uv : TEXCOORD0; float4 color : COLOR; float4 clipDistance : TEXCOORD1; float3 world : TEXCOORD2; float4 wetness : TEXCOORD3; float4 liquidMotion : TEXCOORD4; float4 digestionRegion : TEXCOORD5; float4 swimData : TEXCOORD6; float3 swimRange : TEXCOORD7; float4 affiliationOutline : TEXCOORD8; };
            Output vert(Input v)
            {
                Output o; o.position=TransformObjectToHClip(v.position.xyz); o.world=TransformObjectToWorld(v.position.xyz);
                o.uv=v.uv; o.color=v.color;
                // Tilemaps and item meshes provide only position, UV and color. Never interpret
                // their missing extended streams as actor clipping, swimming or health state.
                o.clipDistance=1; o.wetness=0; o.liquidMotion=0; o.digestionRegion=0;
                o.swimData=0; o.swimRange=0; o.affiliationOutline=0;
                if (_ItemGeometry > .5) o.clipDistance=v.clipDistance;
                if (_CharacterGeometry > .5)
                {
                    o.clipDistance=v.clipDistance; o.wetness=v.wetness; o.liquidMotion=v.liquidMotion;
                    o.digestionRegion=v.digestionRegion; o.swimData=v.swimData;
                    o.swimRange=v.swimRange; o.affiliationOutline=float4(v.affiliationOutline.x,TransformObjectToWorld(float3(v.affiliationOutline.yz,0)).xy,v.affiliationOutline.w);
                }
                return o;
            }
            float4 BeadRandom(float3 key)
            {
                float4 p=frac(key.xyzx*float4(.1031,.1030,.0973,.1099));
                p+=dot(p,p.wzxy+33.33);
                return frac((p.xxyz+p.yzzw)*p.zywx);
            }
            #include "CharacterDigestion.hlsl"
            #if defined(DUNGEON_FACILITY_FRAME)
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
            float3 FrameInk(float3 bytes)
            {
                #if defined(UNITY_COLORSPACE_GAMMA)
                return bytes / 255.0;
                #else
                return SRGBToLinear(bytes / 255.0);
                #endif
            }
            // The atlas and the dining set use two timber ramps. Match only their paint,
            // retaining contours, bedding, hardware and every unrecognized source pixel.
            float3 FacilityFrame(float3 source, bool metal)
            {
                if (all(abs(source - FrameInk(float3(85,41,27))) < .002) || all(abs(source - FrameInk(float3(76,46,28))) < .002))
                    return metal ? FrameInk(float3(42,55,68)) : FrameInk(float3(63,59,60));
                if (all(abs(source - FrameInk(float3(124,73,46))) < .002) || all(abs(source - FrameInk(float3(114,72,44))) < .002))
                    return metal ? FrameInk(float3(68,94,116)) : FrameInk(float3(94,90,98));
                if (all(abs(source - FrameInk(float3(174,107,66))) < .002) || all(abs(source - FrameInk(float3(152,102,62))) < .002))
                    return metal ? FrameInk(float3(126,162,185)) : FrameInk(float3(126,122,130));
                if (all(abs(source - FrameInk(float3(227,173,96))) < .002))
                    return metal ? FrameInk(float3(205,209,210)) : FrameInk(float3(166,163,164));
                return source;
            }
            #endif
            float4 frag(Output v) : SV_Target
            {
                float2 knowledge=mul(_DungeonLocalWorldToCell,float4(v.world,1)).xy;
                if(_CharacterGeometry>.5)
                {
                    float2 owner=mul(_DungeonLocalWorldToCell,float4(v.affiliationOutline.yz,0,1)).xy;
                    owner.y+=_DungeonActorLightLift;
                    DungeonKnowledgeClipCell(owner);
                    knowledge.y+=_DungeonActorLightLift;
                }
                DungeonKnowledgeClipCell(knowledge);
                clip(v.clipDistance.xy); clip(max(v.clipDistance.z,v.clipDistance.w));
                if(abs(v.swimRange.x)>.01 && v.swimData.w>0)
                {
                    // Translate complete native pixel rows; head remains rigid, torso bends.
                    // Undo the mesh's linear shear before applying a whole-pixel displacement.
                    float row=(floor(v.swimData.x*v.swimData.w)+.5)/v.swimData.w;
                    float shift=round(smoothstep(.4,.72,row)*v.swimRange.x);
                    v.uv.x+=v.swimData.y-shift*v.swimData.z;
                    clip(v.uv.x-v.swimRange.y);clip(v.swimRange.z-v.uv.x);
                }
                float4 tex=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,v.uv);
                clip(tex.a*v.color.a-.01);
                if (_Silhouette > .5) return float4(v.color.rgb, tex.a*v.color.a);
                #if defined(DUNGEON_FACILITY_FRAME)
                // FacilitySpriteView supplies white (original), red (stone) or blue (iron).
                if (v.color.g < .5)
                {
                    tex.rgb = FacilityFrame(tex.rgb, v.color.b > .5);
                    v.color.rgb = 1;
                }
                #endif
                if(_HasWetMap>.5 && any(v.wetness.xyz>0))
                {
                    float4 wet=SAMPLE_TEXTURE2D(_WetMap,sampler_WetMap,v.uv);
                    int channel=(int)round(wet.a*255);
                    float amount=SAMPLE_TEXTURE2D(_GarmentWetness,sampler_GarmentWetness,
                        float2((channel+.5)*_GarmentWetness_TexelSize.x,v.wetness.w*_GarmentWetness_TexelSize.y)).r;
                    // The wet endpoint already contains the real underwear/body beneath pale fabric.
                    // Keep opaque silhouette/depth; never reveal the scenery through the actor.
                    float wetAmt = saturate(amount);
                    tex.rgb=lerp(tex.rgb,wet.rgb,wetAmt);
                    // Each region renews independently. New events choose new source-pixel
                    // positions/lifetimes; the figure's lookup row separates identical outfits.
                    // An event keeps its trajectory until it fades, including during a pause.
                    float2 pixel=floor(frac(v.uv*_MainTex_TexelSize.zw/128)*128);
                    float actor=floor(v.wetness.w);
                    float4 surfaceSample=SAMPLE_TEXTURE2D(_SurfaceMap,sampler_SurfaceMap,v.uv);
                    // Crisp native source-pixel wet fabric cling, tension creases (주름), and wet fur clumping
                    if (wetAmt > .12 && channel >= 2)
                    {
                        float lum = dot(tex.rgb, float3(.299, .587, .114));
                        float interior = smoothstep(.045, .13, lum);
                        float wStr = saturate((wetAmt - .12) * 1.25) * interior;
                        float2 surfNorm = _HasSurfaceMap > .5 ? (surfaceSample.rg * 255.0 - 128.0) / 127.0 : float2(0, 0);
                        if (channel >= 3)
                        {
                            // Garment fabric: cooler damp darkening + curved tension folds + contour cling shading
                            float cx = pixel.x - 64.0;
                            float drape = sqrt(cx * cx * 0.22 + 6.0) * 0.58;
                            float foldPhase = pixel.y * 0.64 - drape + sin(pixel.x * 0.22 + actor * 1.37) * 0.90;
                            float creaseShadow = step(0.68, sin(foldPhase));
                            float creaseRidge = step(0.76, sin(foldPhase - 0.95));
                            float clingCurve = saturate(-surfNorm.y * 0.72 + abs(surfNorm.x) * 0.30);

                            // Damp cloth cools & deepens slightly while preserving crisp pixel outlines
                            tex.rgb *= lerp(float3(1, 1, 1), float3(0.86, 0.89, 0.94), wStr * 0.50);
                            // Contour-hugging cling shadow along bust/waist/hem curves
                            tex.rgb *= lerp(float3(1, 1, 1), float3(0.78, 0.81, 0.87), clingCurve * wStr * 0.48);
                            // Crisp 1px tension wrinkle troughs & adjacent damp specular fold ridges
                            tex.rgb *= lerp(float3(1, 1, 1), float3(0.70, 0.74, 0.82), creaseShadow * wStr * 0.68);
                            tex.rgb = lerp(tex.rgb, tex.rgb * 1.15 + float3(0.03, 0.05, 0.07), creaseRidge * wStr * 0.45);
                        }
                        else
                        {
                            // Hair & fur (channel == 2): subtle vertical damp clumping & glossy wet strands
                            float clump = step(0.76, sin(pixel.x * 0.88 + sin(pixel.y * 0.16 + actor) * 0.7));
                            tex.rgb *= lerp(float3(1, 1, 1), float3(0.86, 0.88, 0.92), wStr * 0.32);
                            tex.rgb *= lerp(float3(1, 1, 1), float3(0.80, 0.83, 0.88), clump * wStr * 0.42);
                        }
                    }
                    float2 shifted=pixel+floor(BeadRandom(float3(actor,7,19)).xy*float2(12,17));
                    float2 block=floor(shifted/float2(12,17));
                    float4 region=BeadRandom(float3(block,actor+1));
                    float period=lerp(3.1,6.8,region.x);
                    float clock=_CharacterWetTime/period+region.y;
                    float4 birth=BeadRandom(float3(block+float2(17,43)*floor(clock),actor+97));
                    float age=frac(clock)*period-.15-birth.z*.65;
                    float life=lerp(1.1,2.2,birth.w);
                    float progress=saturate(age/life);
                    float2 bead=floor(birth.xy*float2(12,17));
                    float travel=floor(min(bead.y,6)*frac(birth.z*13.7));
                    bead.y-=floor(travel*progress*progress);
                    float2 offset=shifted-block*float2(12,17)-bead;
                    float visible=saturate(age/.18)*saturate((life-age)/.35);
                    float core=(1-step(.5,abs(offset.x)))*(1-step(.5,abs(offset.y)));
                    float tail=(1-step(.5,abs(offset.x)))*(1-step(.5,abs(offset.y+1)));
                    float strength=surfaceSample.a;
                    float glisten=visible*saturate((amount-.15)*1.4)*strength;
                    tex.rgb=lerp(tex.rgb,half3(.71,.86,.89),tail*glisten*.5);
                    tex.rgb=lerp(tex.rgb,half3(.93,.98,1),core*glisten);
                }
                float4 liquid=SAMPLE_TEXTURE2D(_LiquidMap,sampler_LiquidMap,v.uv);
                if(_CharacterGeometry>.5 && liquid.r>.01)
                {
                    float2 p=floor(frac(v.uv*_MainTex_TexelSize.zw/128)*128);
                    float t=floor(_CharacterLiquidTime*12)/12*max(.1,liquid.b*4);
                    float seed=v.liquidMotion.y*37;
                    float settling=exp2(-max(0,_CharacterLiquidTime-v.liquidMotion.x)*2.2);
                    float ripple=sin(p.y*.32-t*7+seed)*settling;
                    float curved=floor(p.x+sin(p.y*.17+t*.6+seed)*3+ripple*2);
                    float band=frac((curved+p.y*.12-t*2+seed)/27);
                    float reflection=(1-step(.055,band))*lerp(.25,.8,liquid.g);
                    float2 region=floor(p/float2(16,24));
                    float4 random=BeadRandom(float3(region,seed));
                    float2 bubble=float2(region.x*16+3+floor(random.x*10+sin(t+random.y*9)),
                        region.y*24+floor(frac(random.y+t*(.11+random.z*.07))*24));
                    float2 delta=abs(p-bubble);
                    float radius=1+step(.65,random.w);
                    float ring=(1-step(.55,abs(length(delta)-radius)))*step(random.z,liquid.a)*step(.22,liquid.g);
                    float sparkle=ring*(p.x<=bubble.x && p.y>=bubble.y ? .8:.22);
                    float3 volume=tex.rgb*lerp(1.12,.82,liquid.g);
                    volume=CharacterDigest(volume,tex.rgb,p,v.liquidMotion.zw,v.digestionRegion,_CharacterLiquidTime,seed);
                    // Liquid response follows the authored/dyed pigment. A fixed
                    // cyan highlight made neutral grayscale gel look blue again.
                    volume+=.12*(.5+.5*ripple)*settling*.22;
                    float3 liquidHighlight=lerp(tex.rgb,float3(1,1,1),.70);
                    volume=lerp(volume,liquidHighlight,saturate(reflection*.62+sparkle));
                    tex.rgb=lerp(tex.rgb,volume,liquid.r);
                    tex.a*=lerp(1,lerp(.58,1,liquid.g),liquid.r);
                }
                if (_CharacterGeometry > .5 && v.affiliationOutline.w > .01)
                {
                    // Warm hot-spring soak cheek blush (홍조) — applied softly ONLY to warm skin pixels on cheeks & upper face!
                    float blush = saturate(v.affiliationOutline.w);
                    float2 tilePx = floor(frac(v.uv * _MainTex_TexelSize.zw / 128.0) * 128.0);
                    // Detect warm pale skin pixels (excludes dark outlines, green eyes, hair/fur, white cloth)
                    float isSkin = step(0.32, tex.r) * step(0.14, tex.g)
                        * step(tex.g * 1.12, tex.r) * step(tex.b * 1.05, tex.g)
                        * step(0.06, tex.r - tex.b);
                    // Left & right cheek ellipses directly under eyes in 128x128 bottom-left tile coords (fits both female & male)
                    float2 dL = (tilePx - float2(46.0, 94.5)) / float2(2.8, 2.2);
                    float2 dR = (tilePx - float2(53.5, 95.0)) / float2(2.8, 2.2);
                    float cheekL = saturate(1.0 - dot(dL, dL));
                    float cheekR = saturate(1.0 - dot(dR, dR));
                    float cheekMask = max(cheekL, cheekR);
                    // Very gentle overall warm rosy flush across face & shoulders (y=76..102)
                    float warmBody = step(76.0, tilePx.y) * step(tilePx.y, 102.0) * step(38.0, tilePx.x) * step(tilePx.x, 64.0) * 0.14;
                    float flushAmt = saturate(cheekMask * 0.88 + warmBody) * isSkin * blush;
                    float3 rosy = float3(min(1.0, tex.r * 1.05 + 0.075), tex.g * 0.54, tex.b * 0.58);
                    tex.rgb = lerp(tex.rgb, rosy, flushAmt);
                }
                float4 light = 0;
                float2 lightCell = mul(_DungeonWorldToCell,float4(v.world,1)).xy;
                if (_CharacterGeometry > .5) lightCell.y += _DungeonActorLightLift;
                lightCell.y += _LightCellOffsetY;
                float boundaryX = lightCell.x;
                bool boundarySurface = _WallSurface > .5 && (_WallSurface < 1.5 || abs(boundaryX-round(boundaryX)) <= _WallHalfWidth);
                half3 baseRgb = tex.rgb * v.color.rgb;
                half3 color = boundarySurface ? DungeonBoundaryLightAtCell(baseRgb, lightCell, false)
                    : DungeonLightAtCell(baseRgb, lightCell, light);
                if (_CharacterGeometry < .5 && _ItemGeometry < .5 && !boundarySurface && _UnlitArtwork < .5 && light.w < .5)
                {
                    // Outdoor foliage props (oak trees, terrace planters) shift naturally with the world season.
                    half3 seasonalBase = DungeonSeasonalFoliage(baseRgb, lightCell, true);
                    // Crisp snow dusting on upper sky-exposed outdoor canopy texels during winter/snow
                    float snowCov = _DungeonSeasonTint.a;
                    half3 baseS = sqrt(max(baseRgb, 0.0h));
                    if (snowCov > .05 && (baseS.g - max(baseS.r, baseS.b)) > .02)
                    {
                        float a1 = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, v.uv + float2(0, _MainTex_TexelSize.y), 0).a;
                        float a2 = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, v.uv + float2(0, _MainTex_TexelSize.y * 2.0), 0).a;
                        float topCap = max(step(a1, .5), step(a2, .5) * .85);
                        float h = frac(sin(dot(floor(lightCell * 32.0), float2(127.1, 311.7))) * 43758.5453);
                        float mask = topCap * step(1.0 - snowCov, h * .55 + .45);
                        half3 snowLin = h > .4 ? half3(.86h, .93h, .96h) : half3(.50h, .63h, .76h);
                        seasonalBase = lerp(seasonalBase, snowLin, (half)(mask * saturate(snowCov * 1.25)));
                    }
                    color = DungeonLightAtCell(seasonalBase, lightCell, light);
                }
                if (_CharacterGeometry < .5 && _ItemGeometry < .5 && !boundarySurface && _UnlitArtwork < .5)
                {
                    float indoorMask, rawLevel;
                    half roomAo = DungeonRoomAO(lightCell, indoorMask, rawLevel);
                    color *= lerp(1.0h, roomAo, 0.65h);
                }
                if (_UnlitArtwork < .5)
                    color = DungeonApplyGi(color, baseRgb, v.world, false, light.w, light.z);
                if(_UnlitArtwork>.5)color=tex.rgb*v.color.rgb;
                if (_SurfaceLighting > .5 && _DungeonLightEnabled > .5 && any(_DungeonSurfaceParams.xyz > 0))
                {
                    float moon = _DungeonSurfaceParams.x * (1-light.w) * saturate(light.z*12);
                    float lamp = _DungeonSurfaceParams.y * light.w * saturate((light.z-.09)*2);
                    float sun = _DungeonSurfaceSun.a * (1-light.w) * saturate((light.z-.15)*1.5);
                    // Light direction is in cell space. Derivatives map it to this sprite's actual orientation,
                    // including left-facing and reclining actors, without per-actor normal meshes.
                    float2 cell = lightCell;
                    float skyVisibility = DungeonSkyVisibility(cell);
                    moon *= skyVisibility; sun *= skyVisibility;
                    float2 dx=ddx(cell), dy=ddy(cell);
                    float determinant=dx.x*dy.y-dx.y*dy.x;
                    float2 direction = lamp > max(moon,sun) ? light.xy + float2(0,.015) : _DungeonSkyDirection.xy;
                    float2 screen = float2(direction.x*dy.y-direction.y*dy.x, dx.x*direction.y-dx.y*direction.x);
                    screen *= determinant < 0 ? -1 : 1;
                    float2 uvDirection = (ddx(v.uv)*screen.x+ddy(v.uv)*screen.y)*_MainTex_TexelSize.zw;
                    uvDirection *= rsqrt(max(dot(uvDirection,uvDirection),1e-20));
                    float facing, metal = 0, metalEdge = 0;
                    if (_HasSurfaceMap > .5)
                    {
                        float3 surface = SAMPLE_TEXTURE2D(_SurfaceMap,sampler_SurfaceMap,v.uv).rgb;
                        float2 edge = (surface.rg*255-128)/127;
                        facing = floor(saturate(dot(edge,uvDirection))*3+.001)/3;
                        metal = surface.b;
                        // The authored metal boundary gets a steady one-source-pixel reflection.
                        // It follows the same light direction even when the moving glint is elsewhere.
                        float2 stepUv = round(uvDirection)*_MainTex_TexelSize.xy;
                        metalEdge = metal*(1-SAMPLE_TEXTURE2D(_SurfaceMap,sampler_SurfaceMap,v.uv+stepUv).b);
                    }
                    else
                    {
                        // Furniture needs only the neighbour towards the light, not four normal samples.
                        // A one-texel step retains a crisp contour and does not classify stone/linen as metal.
                        float2 stepUv = round(uvDirection)*_MainTex_TexelSize.xy;
                        facing = 1 - SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,v.uv+stepUv).a;
                    }
                    half3 rim = _DungeonSurfaceMoon.rgb*moon + _DungeonSurfaceWarm.rgb*lamp + _DungeonSurfaceSun.rgb*sun;
                    // Integer source-pixel stripes, not a blurred bloom or a screen-sized scan.
                    float2 pixel=floor(v.uv*_MainTex_TexelSize.zw);
                    float band=frac((pixel.x+floor(pixel.y*.5))/64 - floor(_DungeonSurfaceTime*12)/12*_DungeonSurfaceParams.w);
                    float exposure=lerp(skyVisibility,1,light.w);
                    float reflection=max(step(band,.025)*metal,metalEdge*.35);
                    float glint=reflection*_DungeonSurfaceParams.z*saturate(light.z*3)*exposure;
                    half3 outdoors=lerp(_DungeonSurfaceMoon.rgb,_DungeonSurfaceSun.rgb,_DungeonDayLook.z);
                    half3 specular=lerp(outdoors,_DungeonSurfaceWarm.rgb,light.w);
                    color = max(0,color + (rim*facing + specular*glint)*v.color.rgb);
                    // Only authored metal glints exceed SDR white and enter the bloom extraction.
                    color += specular * reflection*saturate(light.z*3) * _DungeonDayLook.w*exposure;
                }
                if(v.affiliationOutline.x>.5)
                {
                    float edge;
                    if(_HasSurfaceMap>.5)
                    {
                        // Reuse the composited one-source-pixel boundary, including clothing.
                        float2 normal=SAMPLE_TEXTURE2D(_SurfaceMap,sampler_SurfaceMap,v.uv).rg*255-128;
                        edge=step(1,max(abs(normal.x),abs(normal.y)));
                    }
                    else
                    {
                        float2 pixel=_MainTex_TexelSize.xy;
                        float neighbours=min(min(SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,v.uv+float2(pixel.x,0)).a,
                            SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,v.uv-float2(pixel.x,0)).a),
                            min(SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,v.uv+float2(0,pixel.y)).a,
                            SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,v.uv-float2(0,pixel.y)).a));
                        edge=1-step(.5,neighbours);
                    }
                    float4 outline=v.affiliationOutline.x>1.5 ? _VisitorOutlineColor : _HostileOutlineColor;
                    color=lerp(color,outline.rgb,edge*outline.a);
                }
                return float4(color,tex.a*v.color.a);
            }
            ENDHLSL
        }
    }
}
