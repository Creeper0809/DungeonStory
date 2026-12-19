#ifndef DUNGEON_LOCAL_EXPLORATION_INCLUDED
#define DUNGEON_LOCAL_EXPLORATION_INCLUDED
TEXTURE2D(_DungeonLocalKnowledge); SAMPLER(sampler_DungeonLocalKnowledge);
float4x4 _DungeonLocalWorldToCell;
float4 _DungeonLocalKnowledgeSize;
float _DungeonLocalKnowledgeEnabled;
#include "DungeonLighting.hlsl"
TEXTURE2D(_DungeonVisibilityHeights); SAMPLER(sampler_DungeonVisibilityHeights);
// Height lookup origin/scale, flat landscape height, world-to-cell height scale.
float4 _DungeonVisibilityLandscape;
// Outdoor light, visibility threshold, authored terrain lip depth.
float4 _DungeonVisibilityOutside;
// Native pixel density (x/y), edge softness, fully clear light.
float4 _DungeonVisibilityStyle;
// R: unknown 0; remembered interior/exterior 127/96; visible interior/exterior 255/224.
// G: floor lip in cells. B: last observed rock. A: remembered boundary bits / 255.
struct DungeonVisibilityCell
{
    float light, warm, known, open, exterior, lip;
    uint edges;
};
DungeonVisibilityCell DungeonReadVisibilityCell(int2 cell)
{
    DungeonVisibilityCell result=(DungeonVisibilityCell)0;
    if(all(cell>=0) && all(cell<(int2)_DungeonLocalKnowledgeSize.xy))
    {
        float4 light=LOAD_TEXTURE2D(_DungeonLightField,cell);
        float4 knowledge=LOAD_TEXTURE2D(_DungeonLocalKnowledge,cell);
        result.light=light.r; result.warm=light.g; result.open=light.a;
        result.known=step(.75,knowledge.r); result.lip=knowledge.g;
        result.edges=(uint)round(light.b*255);
        // Indoor tint is diffused across doorways. Use the observed area for visibility.
        result.exterior = light.a * step(.8,knowledge.r) * (1-step(.95,knowledge.r));
    }
    else
    {
        float height=_DungeonVisibilityLandscape.z;
        if(_DungeonVisibilityLandscape.y>0)
            height=SAMPLE_TEXTURE2D_LOD(_DungeonVisibilityHeights,sampler_DungeonVisibilityHeights,
                float2((cell.x+.5-_DungeonVisibilityLandscape.x)*_DungeonVisibilityLandscape.y,.5),0).r*_DungeonVisibilityLandscape.w;
        result.open=step(height,cell.y+.5);
        result.exterior=result.open;
        result.light=result.open*_DungeonVisibilityOutside.x;
        result.known=result.open;
        result.lip=result.open*(cell.y-1<height ? _DungeonVisibilityOutside.z:0);
    }
    return result;
}
bool DungeonSurfaceOwner(float2 p,out float2 owner)
{
    owner=p;
    if(_DungeonLocalKnowledgeEnabled<.5)return false;
    int2 above=(int2)floor(p)+int2(0,1);
    DungeonVisibilityCell surface=DungeonReadVisibilityCell(above);
    if(surface.known<.5 || surface.light<_DungeonVisibilityOutside.y || surface.lip<=0 || p.y<above.y-surface.lip)return false;
    owner.y=above.y+.01;
    return true;
}
bool DungeonCellIsVisibleFloorSlab(int2 cell)
{
    DungeonVisibilityCell c=DungeonReadVisibilityCell(cell);
    if(c.known>.5)return true;
    if(c.open>.5)return false;
    DungeonVisibilityCell above=DungeonReadVisibilityCell(cell+int2(0,1));
    return above.known>.5 && above.lip>0;
}
void DungeonAccumulateRockLight(float2 p, int2 nearCell, DungeonVisibilityCell source,
    inout float visibility, inout half3 incident)
{
    float2 delta=max(max(nearCell-p,p-nearCell-1),0);
    float maxReach = source.exterior > .5 ? 2.0 : 1.0;
    float reach=1-smoothstep(.16,maxReach,length(delta));
    visibility=max(visibility,reach*lerp(.5,1,smoothstep(0,_DungeonVisibilityStyle.w,source.light)));
    half3 sunshine=half3(1+_DungeonDayLook.x*.35,1+_DungeonDayLook.x*.1,1-_DungeonDayLook.x);
    half3 tint=lerp(_DungeonDarkTint.rgb,lerp(sunshine,_DungeonWarmTint.rgb,source.warm),saturate(source.light));
    incident=max(incident,tint*reach);
}

// One surface rule for playable cells and generated scenery. The storage adapter above
// is the only place which distinguishes them. Walls gate light from both directions.
float DungeonSurfaceVisibility(float2 p,out half3 incident)
{
    incident=0;
    if(_DungeonLocalKnowledgeEnabled<.5)return 1;
    p=(floor(p*_DungeonVisibilityStyle.xy)+.5)/_DungeonVisibilityStyle.xy;
    float2 owner;
    if(DungeonSurfaceOwner(p,owner))p=owner;
    int2 cell=(int2)floor(p);
    DungeonVisibilityCell center=DungeonReadVisibilityCell(cell);
    if(center.open>.5)
    {
        if(center.exterior>.5)return 1;
        if(center.known<.5)return 0;
        float distanceToDark=1;
        [unroll] for(int y=-1;y<=1;y++)
        [unroll] for(int x=-1;x<=1;x++)
        {
            int2 nearCell=cell+int2(x,y);
            DungeonVisibilityCell near=DungeonReadVisibilityCell(nearCell);
            if(near.known>.5)continue;
            // Solid slabs beneath a visible floor lip (below or beside a stepped room/basin)
            // render as lit floor trim, not dark unexplored void.
            if(y<=0 && DungeonCellIsVisibleFloorSlab(nearCell))continue;
            // Never leak corner darkness diagonally past two visible/floor-lipped cardinal neighbors.
            if(x!=0 && y<0 && DungeonCellIsVisibleFloorSlab(cell+int2(x,0)) && DungeonCellIsVisibleFloorSlab(cell+int2(0,y)))continue;
            float2 delta=max(max(nearCell-p,p-nearCell-1),0);
            distanceToDark=min(distanceToDark,length(delta));
        }
        float4 response;
        incident=DungeonLightAtCell(half3(1,1,1),p,response);
        // The light field already shades the art. Keep currently visible walking surfaces
        // legible right up to a survey boundary without extending sight through that boundary.
        float daylight = smoothstep(0,_DungeonVisibilityStyle.w,response.z);
        float border = smoothstep(0,max(.001,_DungeonVisibilityStyle.z),distanceToDark);
        // Feather the visible side only. The first few pixels meet the unknown region
        // at black while the centre of even a one-cell tunnel stays readable.
        float feather = smoothstep(0,max(.001,_DungeonVisibilityStyle.z*.42),distanceToDark);
        float visibility = lerp(.58,1,daylight) * lerp(.85,1,border);
        return feather * lerp(visibility,1,smoothstep(.45,.95,1-center.warm));
    }
    bool inMap = all(cell>=0) && all(cell<(int2)_DungeonLocalKnowledgeSize.xy);
    if (center.known<.5 && inMap) return 0;
    float visibility=0;
    [unroll] for(int y=-1;y<=1;y++)
    [unroll] for(int x=-1;x<=1;x++)
    {
        if(x==0 && y==0)continue;
        int2 nearCell=cell+int2(x,y);
        DungeonVisibilityCell source=DungeonReadVisibilityCell(nearCell);
        if(source.open<.5 || source.known<.5 || source.light<_DungeonVisibilityOutside.y)continue;
        uint xEdge=x<0?1u:2u,yEdge=y<0?4u:8u;
        uint oppositeX=x<0?2u:1u,oppositeY=y<0?8u:4u;
        if((x!=0 && ((center.edges & xEdge)!=0u || (source.edges & oppositeX)!=0u)) ||
            (y!=0 && ((center.edges & yEdge)!=0u || (source.edges & oppositeY)!=0u)))continue;
        if(x!=0 && y!=0)
        {
            DungeonVisibilityCell horizontal=DungeonReadVisibilityCell(cell+int2(x,0));
            DungeonVisibilityCell vertical=DungeonReadVisibilityCell(cell+int2(0,y));
            if((horizontal.edges & yEdge)!=0u || (vertical.edges & xEdge)!=0u)continue;
        }
        DungeonAccumulateRockLight(p,nearCell,source,visibility,incident);
    }
    // Second ring (radius 2.0) for exterior sky light so vertical cliffs, diagonal stairs,
    // and outside-map terrain fade seamlessly with zero cell-boundary notches.
    [unroll] for(int dy=-1;dy<=2;dy++)
    [unroll] for(int dx=-2;dx<=2;dx++)
    {
        if (abs(dx) <= 1 && dy <= 1) continue;
        int2 nearCell=cell+int2(dx,dy);
        DungeonVisibilityCell source=DungeonReadVisibilityCell(nearCell);
        if(source.exterior<.5 || source.known<.5 || source.light<_DungeonVisibilityOutside.y)continue;
        uint blocked = (dy > 0 ? 4u : dy < 0 ? 8u : 0u) | (dx < 0 ? 2u : dx > 0 ? 1u : 0u);
        if ((source.edges & blocked) != 0u) continue;
        DungeonAccumulateRockLight(p,nearCell,source,visibility,incident);
    }
    return saturate(visibility);
}
bool DungeonKnowledgeIsKnownExterior(float3 world)
{
    if(_DungeonLocalKnowledgeEnabled<.5) return false;
    float2 cell=mul(_DungeonLocalWorldToCell,float4(world,1)).xy;
    if(any(cell<0) || any(cell>=_DungeonLocalKnowledgeSize.xy)) return false;
    float state=LOAD_TEXTURE2D(_DungeonLocalKnowledge,(int2)floor(cell)).r;
    return (state>.3 && state<.45) || (state>.8 && state<.95);
}
void DungeonKnowledgeClipCell(float2 cell)
{
    if(_DungeonLocalKnowledgeEnabled<.5) return;
    // Backgrounds outside the logical map are independent of local knowledge.
    if(any(cell<0) || any(cell>=_DungeonLocalKnowledgeSize.xy)) return;
    float visible=LOAD_TEXTURE2D(_DungeonLocalKnowledge,(int2)floor(cell)).r;
    clip(visible-.75);
}
void DungeonKnowledgeClip(float3 world)
{
    DungeonKnowledgeClipCell(mul(_DungeonLocalWorldToCell,float4(world,1)).xy);
}
void DungeonFloorKnowledgeClip(float3 world)
{
    float2 cell=mul(_DungeonLocalWorldToCell,float4(world,1)).xy,owner;
    DungeonSurfaceOwner(cell,owner);
    DungeonKnowledgeClipCell(owner);
}
#endif
