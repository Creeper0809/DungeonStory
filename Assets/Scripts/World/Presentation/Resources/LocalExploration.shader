Shader "DungeonStory/World/LocalExploration"
{
    Properties { _MainTex("Remembered art",2D)="white" {} _PlanOverlay("Plan overlay",Float)=0 }
    SubShader
    {
        Tags { "Queue"="Overlay+900" "RenderType"="Transparent" "RenderPipeline"="UniversalPipeline" }
        Pass
        {
            Cull Off ZWrite Off ZTest Always Blend SrcAlpha OneMinusSrcAlpha
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex vert
            #pragma fragment frag
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "LocalExploration.hlsl"
            #include "DungeonLighting.hlsl"
            float _PlanOverlay;
            TEXTURE2D(_SurveyWall); SAMPLER(sampler_SurveyWall);
            TEXTURE2D(_SurveyStone); SAMPLER(sampler_SurveyStone);
            float4 _SurveyWallRect, _SurveyStoneRect;
            TEXTURE2D(_MainTex); SAMPLER(sampler_MainTex);
            struct Input { float4 vertex:POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; };
            struct Output { float4 vertex:SV_POSITION; float4 color:COLOR; float2 uv:TEXCOORD0; float3 world:TEXCOORD1; };
            Output vert(Input v) { Output o; o.world=TransformObjectToWorld(v.vertex.xyz); o.vertex=TransformObjectToHClip(v.vertex.xyz); o.color=v.color; o.uv=v.uv; return o; }
            float RockAt(int2 cell)
            {
                if(any(cell<0) || any(cell >= (int2)_DungeonLocalKnowledgeSize.xy)) return 0;
                return step(.9, LOAD_TEXTURE2D(_DungeonLocalKnowledge,cell).b);
            }

            bool VisibleRock(int2 cell)
            {
                if(any(cell<0) || any(cell >= (int2)_DungeonLocalKnowledgeSize.xy)) return false;
                float4 known = LOAD_TEXTURE2D(_DungeonLocalKnowledge,cell);
                return known.r>=.75 && known.b>.9;
            }

            bool KnownOpen(int2 cell)
            {
                if(any(cell<0) || any(cell >= (int2)_DungeonLocalKnowledgeSize.xy)) return false;
                float4 known = LOAD_TEXTURE2D(_DungeonLocalKnowledge,cell);
                return known.r>=.75 && known.b<.9;
            }

            // Opaque rock/soil cross-section for unknown solid corners adjacent to observed exterior cliffs
            // OR observed interior caves/rooms. Paints only generic stone/soil shaded by radial distance,
            // never revealing hidden cavities, ore veins, or room interiors beyond the rock wall.
            half3 SurfaceCorner(float2 p)
            {
                int2 cell = (int2)floor(p);
                bool openAbove = KnownOpen(cell + int2(0, 1));
                p = (floor(p*_DungeonVisibilityStyle.xy)+.5)/_DungeonVisibilityStyle.xy;
                float visibility = 0;
                half3 incident = 0;
                float belowSum = 0;
                float weightSum = 0;
                bool anyExterior = false;
                [unroll] for(int dy=-1; dy<=2; dy++)
                [unroll] for(int dx=-2; dx<=2; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int2 nearCell = cell + int2(dx, dy);
                    DungeonVisibilityCell source = DungeonReadVisibilityCell(nearCell);
                    if (source.open < .5 || source.known < .5 || source.light < _DungeonVisibilityOutside.y) continue;

                    bool isExt = source.exterior > .5;
                    if (isExt && openAbove) continue;
                    // Interior caves/rooms only round off immediate 1-cell diagonal/adjacent rock corners (radius 1.0);
                    // exterior sky light extends 2 cells for deep cliffs and sloped hills.
                    if (!isExt && (abs(dx) > 1 || abs(dy) > 1)) continue;
                    if (isExt && dy < 0) continue;

                    uint blocked = (dy > 0 ? 4u : dy < 0 ? 8u : 0u) | (dx < 0 ? 2u : dx > 0 ? 1u : 0u);
                    if ((source.edges & blocked) != 0u) continue;
                    // For diagonal interior corners, also respect any built structural boundary between the rock and the room.
                    if (!isExt && dx != 0 && dy != 0)
                    {
                        DungeonVisibilityCell hCell = DungeonReadVisibilityCell(cell + int2(dx, 0));
                        DungeonVisibilityCell vCell = DungeonReadVisibilityCell(cell + int2(0, dy));
                        uint xEdge = dx < 0 ? 1u : 2u;
                        uint yEdge = dy < 0 ? 4u : 8u;
                        if ((hCell.edges & yEdge) != 0u || (vCell.edges & xEdge) != 0u) continue;
                    }

                    // Require an observed solid rock face directly adjacent to the open air toward this cell.
                    int stepX = dx > 0 ? -1 : dx < 0 ? 1 : 0;
                    int stepY = dy > 0 ? -1 : dy < 0 ? 1 : 0;
                    bool rockVert = dy != 0 && VisibleRock(nearCell + int2(0, stepY));
                    bool rockSide = dx != 0 && VisibleRock(nearCell + int2(stepX, 0));
                    if (!rockVert && !rockSide) continue;

                    // Never bridge exterior crust across an explored interior cavity.
                    if (isExt)
                    {
                        int2 mid = cell + int2(dx > 0 ? 1 : dx < 0 ? -1 : 0, dy > 0 ? 1 : 0);
                        if (any(mid != nearCell) && KnownOpen(mid)) continue;
                    }

                    float localVis = 0;
                    half3 localInc = 0;
                    DungeonAccumulateRockLight(p, nearCell, source, localVis, localInc);
                    if (localVis > 0.0001)
                    {
                        visibility = max(visibility, localVis);
                        incident = max(incident, localInc);
                        float2 d = max(max(nearCell - p, p - nearCell - 1), 0);
                        belowSum += length(d) * localVis;
                        weightSum += localVis;
                        if (isExt) anyExterior = true;
                    }
                }
                if (visibility <= 0.001) return 0;
                float2 uv = _SurveyStoneRect.xy + frac(p) * _SurveyStoneRect.zw;
                half3 soil = SAMPLE_TEXTURE2D_LOD(_SurveyStone, sampler_SurveyStone, uv, 0).rgb;
                if (anyExterior)
                {
                    float avgDepth = weightSum > 0.0001 ? belowSum / weightSum : 1.0;
                    half3 ambient = DungeonEarthAtDepth(soil, avgDepth);
                    return max(ambient, soil * incident) * visibility;
                }
                // Interior cave rock corner: desaturate soil texture toward cool cave-stone slate so it
                // matches surrounding underground rock with zero brown patch or 90-degree black notch!
                half rockLuma = dot(soil, half3(0.299h, 0.587h, 0.114h));
                half3 caveStone = lerp(soil, half3(rockLuma, rockLuma * 1.02h, rockLuma * 1.05h) * 1.12h, 0.72h);
                return caveStone * incident * visibility;
            }

            // Opaque, desaturated relief of the last survey. No live lighting, objects or inventory.
            half3 Memory(float2 p, float4 record)
            {
                float2 pixel = floor(p * _DungeonVisibilityStyle.xy);
                float2 f = frac((pixel + .5) / _DungeonVisibilityStyle.xy);
                float2 wallUV = float2(f.x,frac(p.y/3));
                half3 art = record.b>.25
                    ? SAMPLE_TEXTURE2D_LOD(_SurveyStone,sampler_SurveyStone,_SurveyStoneRect.xy+f*_SurveyStoneRect.zw,0).rgb
                    : SAMPLE_TEXTURE2D_LOD(_SurveyWall,sampler_SurveyWall,_SurveyWallRect.xy+wallUV*_SurveyWallRect.zw,0).rgb;
                float grain = saturate(dot(art,half3(.2126,.7152,.0722))*5);
                if(record.b>.9) return half3(.004,.007,.012) * (.6 + .8*grain);
                int2 c = (int2)floor(p);
                uint bits = (uint)round(record.a*255);
                float4 wall = max(float4((bits&1u)!=0u,(bits&2u)!=0u,(bits&4u)!=0u,(bits&8u)!=0u),
                    float4(RockAt(c-int2(1,0)),RockAt(c+int2(1,0)),RockAt(c-int2(0,1)),RockAt(c+int2(0,1))));
                float4 dist = float4(f.x,1-f.x,f.y,1-f.y);
                float4 trim = wall * (1-smoothstep(.02,.085,dist));
                float rim = max(max(trim.x,trim.y), max(trim.z,trim.w));
                float recess = saturate(dot(wall, 1-smoothstep(.06,.44,dist)));
                half3 base = half3(.012,.022,.035) * (1-.36*recess) * (.62 + .85*grain);
                return lerp(base,half3(.033,.051,.079),rim);
            }

            half4 frag(Output v):SV_Target
            {
                if (_PlanOverlay>.5) return v.color;
                float2 p = mul(_DungeonLocalWorldToCell,float4(v.world,1)).xy;
                if (_DungeonLocalKnowledgeEnabled>.5 && all(p>=0) && all(p<_DungeonLocalKnowledgeSize.xy))
                {
                    float4 record = LOAD_TEXTURE2D(_DungeonLocalKnowledge,(int2)floor(p));
                    if (record.r<.75)
                    {
                        float2 owner;
                        if (!DungeonSurfaceOwner(p,owner))
                            return record.r>.25 ? half4(record.b>.9 ? max(Memory(p,record), SurfaceCorner(p)) : Memory(p,record),1) : half4(SurfaceCorner(p),1);
                    }
                }
                half3 incident;
                return half4(0,0,0,1-DungeonSurfaceVisibility(p,incident));
            }
            ENDHLSL
        }
    }
}
