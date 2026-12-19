Shader "DungeonStory/World/DungeonBackdrop"
{
    Properties { _MainTex("Sprite", 2D) = "white" {} _Haze("Haze", Vector) = (0,1,0,0) _Sky("Sky", Color) = (0,0,0,1) }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "DungeonLighting.hlsl"
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_Heights); SAMPLER(sampler_Heights);
            CBUFFER_START(UnityPerMaterial)
            float4 _Haze, _Sky;
            float4 _MainTex_TexelSize;
            float _TopFade, _SeededClip, _GroundInset;
            float4 _HeightLookup, _NativeLayer, _PlayableMapBounds;
            float4 _Canopy;
            float _CanopyOffset, _SnowCoverage;
            float4x4 _BackdropWorldToLocal, _BackdropLocalToWorld;
            CBUFFER_END
            struct Input { float4 vertex:POSITION; float2 uv:TEXCOORD0; float4 color:COLOR; };
            struct Output { float4 vertex:SV_POSITION; float2 uv:TEXCOORD0; float4 color:COLOR; float2 local:TEXCOORD1; };
            Output vert(Input v)
            {
                Output o; o.uv=v.uv; o.color=v.color;
                float3 world=TransformObjectToWorld(v.vertex.xyz);
                float3 local=mul(_BackdropWorldToLocal,float4(world,1)).xyz;
                if (_SeededClip > .5 && _NativeLayer.y > 0)
                {
                    float padding=(v.uv.y-.5)*2*_NativeLayer.z;
                    local.y+=padding; o.uv.y+=padding/_NativeLayer.y;
                    world=mul(_BackdropLocalToWorld,float4(local,1)).xyz;
                }
                o.local=local.xy; o.vertex=TransformWorldToHClip(world); return o;
            }
            float canopyHash(float p)
            {
                p=frac(p*.1031); p*=p+33.33; p*=p+p; return frac(p);
            }
            float canopyNoise(float p)
            {
                float i=floor(p), t=frac(p); t=t*t*(3-2*t);
                return lerp(canopyHash(i),canopyHash(i+1),t);
            }
            half4 frag(Output v):SV_Target
            {
                float2 uv=v.uv;
                float2 ground=0;
                if (_SeededClip > .5)
                {
                    float column=(floor(v.local.x/_HeightLookup.z)+.5)*_HeightLookup.z;
                    ground=SAMPLE_TEXTURE2D_LOD(_Heights,sampler_Heights,
                        float2((column-_HeightLookup.x)*_HeightLookup.y,.5),0).rg;
                    float clipGround = (_PlayableMapBounds.y > .5 && v.local.x >= _PlayableMapBounds.x && v.local.x < _PlayableMapBounds.y)
                        ? (ground.x - _PlayableMapBounds.w * 2.0) : ground.x;
                    clip(v.local.y-clipGround+_GroundInset);
                    if (_NativeLayer.y > 0)
                    {
                        // Ground-hugging foreground meadow smoothly tracks a C0-continuous averaged terrain contour
                        // (manual linear interpolation across Point-filtered _Heights -> zero 1-cell vertical cuts!).
                        if (_NativeLayer.w > .5)
                        {
                            float stepX = _HeightLookup.z;
                            float cellPos = v.local.x / stepX - 0.5;
                            float cell0 = floor(cellPos);
                            float fracX = cellPos - cell0;
                            float sumA = 0, sumB = 0, wsum = 0;
                            [unroll] for (int k = -3; k <= 3; k++)
                            {
                                float wt = 4.0 - abs((float)k);
                                float xA = (cell0 + k + 0.5) * stepX;
                                float xB = (cell0 + k + 1.5) * stepX;
                                sumA += SAMPLE_TEXTURE2D_LOD(_Heights, sampler_Heights,
                                    float2((xA - _HeightLookup.x) * _HeightLookup.y, .5), 0).r * wt;
                                sumB += SAMPLE_TEXTURE2D_LOD(_Heights, sampler_Heights,
                                    float2((xB - _HeightLookup.x) * _HeightLookup.y, .5), 0).r * wt;
                                wsum += wt;
                            }
                            float smoothGround = lerp(sumA, sumB, fracX) / wsum;
                            uv.y += (_NativeLayer.x - smoothGround) / _NativeLayer.y;
                        }
                        // Authored cliffs and trunks stay rigid. Extend only their bottom row
                        // behind lower foreground ground instead of shearing artwork by column.
                        if (_Canopy.x > 0 && uv.y > .9)
                        {
                            // Only the leafy upper edge varies. Trunks/branches retain
                            // their original positions, texels and proportions.
                            float x=floor((v.local.x-_CanopyOffset)/_Canopy.w)*_Canopy.w;
                            float n=canopyNoise(x/_Canopy.y+_Canopy.z)*.74
                                +canopyNoise(x/(_Canopy.y*.27)+_Canopy.z+137)*.21
                                +canopyNoise(x/(_Canopy.w*12)+_Canopy.z+311)*.05;
                            float edge=round(((n-.12)*_Canopy.x)/_Canopy.w)*_Canopy.w;
                            clip(edge-(uv.y-1)*_NativeLayer.y);
                            // Continue the existing leaf texture above its cropped top.
                            // Mirrored texel rows keep native pixel size and join at row zero.
                            float topRows=_MainTex_TexelSize.y*64;
                            if (uv.y >= 1) uv.y=1-(1-abs(frac((uv.y-1)/(topRows*2))*2-1))*topRows;
                        }
                        else clip(1-uv.y);
                        uv.y=max(uv.y,_MainTex_TexelSize.y*.5);
                    }
                }
                half4 c=SAMPLE_TEXTURE2D(_MainTex,sampler_MainTex,uv);
                if (c.a > .5)
                {
                    // Keep distant backdrop silhouettes cool and quiet (~8% seasonal foliage shift) so foreground trees & crops lead.
                    half3 seasonal = DungeonSeasonalFoliage(c.rgb, v.local, true);
                    c.rgb = lerp(c.rgb, seasonal, 0.08h);
                    // Harmonize muted atmospheric distant forest layers with the active season
                    half3 sTint = half3(1, 1, 1);
                    if (_DungeonSeasonWeights.x > .01) sTint = lerp(sTint, half3(1.04h, 1.00h, 1.04h), (half)_DungeonSeasonWeights.x);
                    if (_DungeonSeasonWeights.y > .01) sTint = lerp(sTint, half3(.95h, 1.04h, .97h), (half)_DungeonSeasonWeights.y);
                    if (_DungeonSeasonWeights.z > .01) sTint = lerp(sTint, half3(1.16h, .96h, .78h), (half)_DungeonSeasonWeights.z);
                    if (_DungeonSeasonWeights.w > .01) sTint = lerp(sTint, half3(.97h, 1.01h, 1.09h), (half)_DungeonSeasonWeights.w);
                    c.rgb *= sTint;
                }
                half3 cs = sqrt(max(c.rgb, 0.0h));
                if (_SnowCoverage > .001 && c.a > .5 && max(cs.g, cs.r) > .24)
                {
                    // Dust upper sky-exposed foliage texels with crisp 2-tone snow scaled by _SnowCoverage.
                    float a1 = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv + float2(0, _MainTex_TexelSize.y), 0).a;
                    float a2 = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv + float2(0, _MainTex_TexelSize.y * 2.0), 0).a;
                    float a3 = SAMPLE_TEXTURE2D_LOD(_MainTex, sampler_MainTex, uv + float2(0, _MainTex_TexelSize.y * 3.0), 0).a;
                    float top1 = step(a1, .5);
                    float top2 = step(a2, .5);
                    float top3 = step(a3, .5);
                    float2 texPx = floor(uv / _MainTex_TexelSize.xy);
                    float n = frac(sin(dot(texPx, float2(127.1, 311.7))) * 43758.5453);
                    float brightLeaf = saturate((max(cs.g, cs.r) - .26) * 3.0);
                    float capMask = max(top1 * step(1.0 - _SnowCoverage, n * .65 + brightLeaf * .35),
                        top2 * step(1.0 - _SnowCoverage * .85, n * .45 + brightLeaf * .55));
                    float shdMask = top3 * step(1.0 - _SnowCoverage * .75, brightLeaf * .65 + n * .35) * (1.0 - capMask);
                    half3 snowHi = half3(.86h, .93h, .96h);
                    half3 snowSh = half3(.50h, .63h, .76h);
                    c.rgb = lerp(c.rgb, snowSh, shdMask * saturate(_SnowCoverage * 1.4));
                    c.rgb = lerp(c.rgb, snowHi, capMask * saturate(_SnowCoverage * 1.4));
                }
                if (_Canopy.x > 0 && v.uv.y > .9)
                {
                    // Transparent holes in the original top strip must not repeat
                    // into tall mirrored slits. Continue the authored leaf base color.
                    half3 leaf=SAMPLE_TEXTURE2D_LOD(_MainTex,sampler_MainTex,float2(.01,.99),0).rgb;
                    c.rgb=lerp(leaf,c.rgb,c.a); c.a=1;
                }
                half l=dot(c.rgb,half3(.2126,.7152,.0722));
                c.rgb=lerp(l.xxx,c.rgb,_Haze.y);
                c.rgb=lerp(c.rgb,_Sky.rgb,_Haze.x);
                // Starbound-style inter-layer atmospheric valley mist along the lower band of each parallax layer.
                // Never sample discrete per-column ground.x here or vertical fog rectangles appear above stair steps.
                float depth01 = saturate(_Haze.x * 2.0);
                if (depth01 > .01)
                {
                    float altPx = max(0.0, uv.y) * _MainTex_TexelSize.w;
                    float mistHeightPx = max(55.0, (depth01 - 0.20) * 500.0);
                    half mistBand = (half)pow(saturate(1.0 - altPx / mistHeightPx), 1.35);
                    half3 mistSky = lerp(_Sky.rgb, half3(0.646h, 0.672h, 0.678h), 0.30h);
                    c.rgb = lerp(c.rgb, mistSky, mistBand * (half)(0.42 * depth01));
                }
                c.rgb *= v.color.rgb;
                c.a*=v.color.a;
                if (_TopFade > 0)
                {
                    float2 pixel = floor(uv / _MainTex_TexelSize.xy);
                    float threshold = frac(sin(dot(pixel, float2(12.9898,78.233))) * 43758.5453);
                    c.a *= step(threshold, saturate((1-uv.y)/_TopFade));
                }
                return c;
            }
            ENDHLSL
        }
    }
}
