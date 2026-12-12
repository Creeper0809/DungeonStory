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
            CBUFFER_START(UnityPerMaterial)
            float4 _Bounds, _Landscape, _SoilRect, _SoilSize, _Sky, _Tint;
            float4 _HeightLookup, _TurfRect, _TurfSize;
            float _Seeded, _ScenerySeed, _DarknessOverlay;
            CBUFFER_END
            struct Input { float4 vertex:POSITION; float2 uv:TEXCOORD0; };
            struct Output { float4 vertex:SV_POSITION; float2 uv:TEXCOORD0; float3 world:TEXCOORD1; };
            Output vert(Input v) { Output o; o.vertex=TransformObjectToHClip(v.vertex.xyz); o.uv=v.uv; o.world=TransformObjectToWorld(v.vertex.xyz); return o; }
            float hash(float n) { return frac(sin((n+_ScenerySeed)*127.1+311.7)*43758.5453); }
            float ridge(float x)
            {
                float k=floor(x), t=frac(x);
                return lerp(hash(k),hash(k+1),t);
            }
            half4 frag(Output v):SV_Target
            {
                float pixel=_Landscape.x;
                float2 p=floor((_Bounds.xy+v.uv*_Bounds.zw)/pixel)*pixel;
                float altitude=p.y-_Landscape.y;
                float mountain=_Landscape.z;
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
                    float skyHeight=saturate(altitude/(mountain*4));
                    color=_Sky.rgb*lerp(half3(1.06,1.01,1.09),half3(.55,.66,.84),floor(skyHeight*24)/24);
                    // Broad cloud banks are world anchored and retain pixel-stepped edges at every zoom.
                    float bank=floor(p.x/_Landscape.w);
                    float cx=(bank+.2+.55*hash(bank+6))*_Landscape.w;
                    float cy=mountain*(1.5+1.5*hash(bank+19));
                    float dx=abs(p.x-cx)/(_Landscape.w*(.16+.12*hash(bank+10)));
                    float edge=(1-dx*dx)*mountain*.095+ridge(p.x/(pixel*48))*mountain*.025;
                    if(dx<1 && abs(altitude-cy)<edge)
                        color=lerp(color,_Sky.rgb*half3(1.25,1.21,1.16),.44);
                    float x=p.x/mountain;
                    float farHeight=mountain*(.58+.5*ridge(x*.67)+.15*ridge(x*3.8));
                    float nearHeight=mountain*(.22+.4*ridge(x*.93+8)+.08*ridge(x*5.3));
                    if(altitude<farHeight)
                    {
                        float face=saturate((farHeight-altitude)/(mountain*.8));
                        color=_Sky.rgb*lerp(half3(.85,.86,1.08),half3(.76,.78,1.02),face);
                    }
                    if(altitude<nearHeight)
                        color=_Sky.rgb*lerp(half3(.69,.75,.94),half3(.59,.68,.88),
                            saturate((nearHeight-altitude)/(mountain*.5)));
                color *= _Tint.rgb;
                if (_Seeded > .5 && p.y < surface.y)
                    color = _Sky.rgb * half3(.46,.65,.60) * _Tint.rgb;
                if (p.y < surface.x && !DungeonKnowledgeIsKnownExterior(v.world))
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
                    color=lerp(color,DungeonEarthLightAtSurface(turf.rgb,v.world,ground),turf.a);
                }
                return half4(color,1);
            }
            ENDHLSL
        }
    }
}
