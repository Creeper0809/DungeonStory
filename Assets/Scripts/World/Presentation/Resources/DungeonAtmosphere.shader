Shader "DungeonStory/World/DungeonAtmosphere"
{
    Properties { [HideInInspector] _DstBlend("Destination blend", Float) = 1 }
    SubShader
    {
        Tags { "Queue"="Transparent" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off ZTest LEqual
            Blend SrcAlpha [_DstBlend]
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"
            #include "DungeonLighting.hlsl"
            CBUFFER_START(UnityPerMaterial)
            float4 _AtmosphereTint, _AtmosphereSettings, _AtmosphereDust;
            float4x4 _AtmosphereCellToWorld;
            float _AtmosphereTime, _AtmospherePixels, _AtmosphereIrregularity;
            CBUFFER_END
            struct Input { float4 vertex:POSITION; float3 uv:TEXCOORD0; };
            struct Output { float4 vertex:SV_POSITION; float3 uv:TEXCOORD0; float2 cell:TEXCOORD1; };
            Output vert(Input v)
            {
                Output o; float3 world=TransformObjectToWorld(v.vertex.xyz);
                if(v.uv.z>.5)
                {
                    float time=_AtmosphereTime*_AtmosphereSettings.w,seed=v.uv.y;
                    float2 drift=float2(sin(time+seed*50)*.22,cos(time*.63+seed*73)*.22);
                    drift=round(drift*_AtmospherePixels)/_AtmospherePixels;
                    world+=mul((float3x3)_AtmosphereCellToWorld,float3(drift,0));
                }
                o.vertex=TransformWorldToHClip(world); o.uv=v.uv;
                o.cell=mul(_DungeonWorldToCell,float4(world,1)).xy; return o;
            }
            float hash(float2 p) { return frac(sin(dot(p,float2(127.1,311.7)))*43758.5453); }
            float noise(float2 p)
            {
                float2 i=floor(p),f=frac(p); f=f*f*(3-2*f);
                return lerp(lerp(hash(i),hash(i+float2(1,0)),f.x),lerp(hash(i+float2(0,1)),hash(i+1),f.x),f.y);
            }
            half4 frag(Output v):SV_Target
            { DungeonKnowledgeClipCell(v.cell);
                if (_DungeonLightEnabled<.5) discard;
                float2 cell=v.cell;
                bool inGrid=all(cell>=0)&&all(cell<_DungeonLightSize.xy);
                float4 light=inGrid?LOAD_TEXTURE2D(_DungeonLightField,(int2)floor(cell)):float4(.4,0,0,1);
                if (light.a<.5 || (!inGrid && cell.y<_AtmosphereDust.w)) discard;
                float time=_AtmosphereTime*_AtmosphereSettings.w;
                float2 pixel=(floor(cell*_AtmospherePixels)+.5)/_AtmospherePixels;
                if (v.uv.z<.5)
                {
                    if (light.g>.5) discard;
                    float surface=SAMPLE_TEXTURE2D_LOD(_DungeonTerrainSurface,sampler_DungeonTerrainSurface,
                        float2(cell.x*_DungeonLightSize.z,.5),0).r;
                    float groundFade=smoothstep(.25,2.6,cell.y-surface);
                    float leaf=noise(float2(dot(pixel,float2(_DungeonSkyDirection.y,-_DungeonSkyDirection.x)),pixel.y*.22)*float2(4,1)+float2(time*.15,time*.07));
                    float opening=lerp(1,lerp(.55,1,leaf),_AtmosphereIrregularity);
                    float shaft=1-smoothstep(.12,1,abs(v.uv.x)/opening);
                    leaf=lerp(1,smoothstep(.23,.72,leaf),_AtmosphereSettings.y);
                    float pulse=.84+.16*sin(time*lerp(.5,1.1,v.uv.y)+v.uv.y*30);
                    float strength=lerp(1,.55+.8*v.uv.y,_AtmosphereIrregularity);
                    return half4(_AtmosphereTint.rgb,shaft*leaf*pulse*strength*_AtmosphereSettings.x*groundFade);
                }
                float phase=frac(time*.7+v.uv.y);
                float life=smoothstep(0,.22,phase)*(1-smoothstep(.68,1,phase));
                float brightness=v.uv.z>1.5 ? .7 : saturate((light.r-.035)*2);
                return half4(lerp(_AtmosphereTint.rgb,half3(.85,.81,.65),light.g*.5),
                    life*brightness*_AtmosphereDust.y);
            }
            ENDHLSL
        }
    }
}
