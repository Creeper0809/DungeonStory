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
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            TEXTURE2D(_Heights); SAMPLER(sampler_Heights);
            CBUFFER_START(UnityPerMaterial)
            float4 _Haze, _Sky;
            float4 _MainTex_TexelSize;
            float _TopFade, _SeededClip, _GroundInset;
            float4 _HeightLookup, _NativeLayer;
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
                if (_SeededClip > .5)
                {
                    float column=(floor(v.local.x/_HeightLookup.z)+.5)*_HeightLookup.z;
                    float2 ground=SAMPLE_TEXTURE2D_LOD(_Heights,sampler_Heights,
                        float2((column-_HeightLookup.x)*_HeightLookup.y,.5),0).rg;
                    clip(v.local.y-ground.x+_GroundInset);
                    if (_NativeLayer.y > 0)
                    {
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
                if (_SnowCoverage > .001 && c.a > .5 && c.g > c.r + .035 && c.g > c.b + .045 && c.g > .24)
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
                    float brightLeaf = saturate((c.g - .28) * 3.2);
                    float capMask = max(top1 * step(1.0 - _SnowCoverage, n * .65 + brightLeaf * .35),
                        top2 * step(1.0 - _SnowCoverage * .85, n * .45 + brightLeaf * .55));
                    float shdMask = top3 * step(1.0 - _SnowCoverage * .75, brightLeaf * .65 + n * .35) * (1.0 - capMask);
                    half3 snowHi = half3(.933, .969, .984);
                    half3 snowSh = half3(.714, .800, .878);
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
                c.rgb=lerp(c.rgb,_Sky.rgb,_Haze.x)*v.color.rgb;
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
