using DungeonStory.World.Spatial;
using WorldGrid = DungeonStory.World.Spatial.Grid;
using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Content;
using DungeonStory.World.Construction;
using DungeonStory.World.Inventory;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonStory.World.Presentation
{
    // One atlas and four tile layers. Static bodies are retained across inventory/tick changes.
    internal sealed class FacilitySpriteView : IDisposable
    {
        private readonly GameObject root;
        private readonly Tilemap[] maps = new Tilemap[4];
        private readonly TilemapRenderer[] renderers = new TilemapRenderer[4];
        private readonly Dictionary<Sprite, Tile> tiles = new();
        private readonly Dictionary<string, FacilityArtCatalogSO.Entry> art;
        private readonly Dictionary<string, Vector3Int> slots = new(StringComparer.Ordinal);
        private readonly HashSet<Vector3Int> occupiedKeys = new();
        private readonly HashSet<string> seen = new(StringComparer.Ordinal);
        private HashSet<string> occupants = new(StringComparer.Ordinal), nextOccupants = new(StringComparer.Ordinal);
        private bool occupantsChanged;
        private readonly List<string> removed = new();
        private readonly Dictionary<(Vector3Int,int), TileChangeData> drawn = new();
        private readonly Material material;
        private readonly ContactShadowBatch contactShadows;
        private readonly FacilityDetailBatch details;
        private readonly FacilityFlameView flames;
        private readonly ItemSpriteBatch workpieces, constructionPiles, selectionOutline;
        private string selectedFacility;
        private readonly ConstructionMaterialStyleSO constructionStyle;
        private readonly HashSet<string> outputItems = new(StringComparer.Ordinal);
        private ConstructionSystem constructionOwner;
        private long constructionRevision = -1;
        private Matrix4x4 constructionMapping;
        private long lightRevision = -1, smokeRevision = -1, waterRevision = -1;
        private long cosmeticSecond = -1;
        private long layout = -1, stock = -1, operation = -1;
        private int phase = -1;
        private Matrix4x4 mapping;
        private FacilitySystem owner;
        private WorldGrid ground;
        private WorldSiteArtSO groundArt;
        private float groundAspect;
        private long groundRevision = -1, constructionGroundRevision = -1;
        private bool groundChanged;
        internal void BindGround(WorldGrid grid, WorldSiteArtSO palette, float aspect)
        {
            groundChanged |= !ReferenceEquals(ground, grid) || groundRevision != grid.TerrainRevision || groundArt != palette || groundAspect != aspect;
            ground = grid; groundArt = palette; groundAspect = aspect; groundRevision = grid.TerrainRevision;
        }
        internal FacilitySpriteView(Transform parent)
        {
            var catalog = Resources.Load<FacilityArtCatalogSO>("FacilityArtCatalog");
            art = catalog ? catalog.Compile() : new Dictionary<string, FacilityArtCatalogSO.Entry>();
            constructionStyle = catalog ? catalog.ConstructionMaterials : null;
            root = new GameObject("Facility sprite layers", typeof(UnityEngine.Grid)); root.transform.SetParent(parent, false);
            contactShadows = new ContactShadowBatch(root.transform,"Furniture contact shadows");
            details = new FacilityDetailBatch(root.transform);
            flames = new FacilityFlameView(root.transform);
            selectionOutline = new ItemSpriteBatch(root.transform,"Selected facility outline",silhouette:true);
            workpieces = new ItemSpriteBatch(root.transform,"Production workpieces");
            constructionPiles = new ItemSpriteBatch(root.transform,"Delivered construction materials");
            material = new Material(Resources.Load<Shader>("LayeredCharacter")) { name = "Facility pixel atlas" };
            material.SetFloat("_SurfaceLighting", 1);
            for (int i=0;i<maps.Length;i++)
            {
                var child = new GameObject(new[]{"Body","Stock","Activity","Foreground"}[i],typeof(Tilemap),typeof(TilemapRenderer));
                child.transform.SetParent(root.transform,false); maps[i]=child.GetComponent<Tilemap>(); maps[i].tileAnchor=Vector3.zero;
                var renderer=child.GetComponent<TilemapRenderer>(); renderer.sharedMaterial=material; renderer.mode=TilemapRenderer.Mode.Chunk;
                renderers[i] = renderer;
                renderer.detectChunkCullingBounds = TilemapRenderer.DetectChunkCullingBounds.Manual;
            }
        }
        internal bool Contains(string definition) => art.ContainsKey(definition);
        internal Vector2 CropRootOffset(string definition) => art.TryGetValue(definition,out var entry)
            ? entry.MountOffset+entry.CropRootOffset : new Vector2(0,.08f);
        internal Vector2 CropRootPosition(string definition, CellCoord cell)
        {
            var foot = new Vector2(cell.X + .5f, cell.Y);
            if (!art.TryGetValue(definition, out var entry)) return foot + new Vector2(0, .08f);
            return GroundedFoot(foot, entry) + entry.MountOffset + entry.CropRootOffset;
        }
        // Derive the cover from the same poses being rendered, never from a seat reservation.
        internal void BeginOccupants() => nextOccupants.Clear();
        internal void AddOccupant(string facility) => nextOccupants.Add(facility);
        internal void EndOccupants()
        {
            occupantsChanged |= !occupants.SetEquals(nextOccupants);
            (occupants, nextOccupants) = (nextOccupants, occupants);
        }
        internal GridInteractionArt.Fixture Pose(in FacilitySnapshot node, GridInteractionArt.Fixture original)
        {
            if(art.TryGetValue(node.Definition.Id,out var entry) && entry.TryAnchor(original.Kind,out var point,out float angle))
                return new GridInteractionArt.Fixture(original,Foot(node)+entry.MountOffset+point,angle,
                    entry.OccupantSurfaceHeight is float height ? Foot(node).y + entry.MountOffset.y + height : null,
                    entry.OccupantVisibleMaxX is float edge ? Foot(node).x + entry.MountOffset.x + edge : null,
                    entry.OccupantCoveredUpperRight is Vector2 cover ? Foot(node)+entry.MountOffset+cover : null);
            return original;
        }
        private Vector2 Foot(in FacilitySnapshot node)
        {
            int minX=0,maxX=0,minY=0;var shape=node.Definition.ShapeAt(node.Rotation);
            for(int s=0;s<shape.Count;s++){var p=shape.GetOffset(s);minX=Math.Min(minX,p.X);maxX=Math.Max(maxX,p.X);minY=Math.Min(minY,p.Y);}
            var foot = new Vector2(node.Cell.X+(minX+maxX+1)*.5f,node.Cell.Y+minY);
            return art.TryGetValue(node.Definition.Id, out var picture) ? GroundedFoot(foot, picture) : foot;
        }
        private Vector2 GroundedFoot(Vector2 foot, FacilityArtCatalogSO.Entry picture)
        {
            if (picture.AlignToWalkSurface && ground != null && groundArt)
                foot.y += DungeonTerrainView.WalkingOffset(ground, groundArt, foot.x, foot.y) * groundAspect;
            return foot;
        }
        internal void SetVisible(bool visible) => root.SetActive(visible);
        internal Vector2 AttachmentCenter(in FacilitySnapshot node) =>
            Foot(node)+art[node.Definition.Id].MountOffset+art[node.Definition.Id].DetailOrigin;
        internal float AttachmentWidth(in FacilitySnapshot node) => art[node.Definition.Id].DetailWidth;
        internal bool TryReadSeating(in FacilitySnapshot node, out Sprite sprite, out float pixel)
        {
            sprite = null; pixel = 0;
            if (!art.TryGetValue(node.Definition.Id, out var picture) || !picture.Seating) return false;
            sprite = picture.Seating; pixel = 1 / picture.PixelsPerCell; return true;
        }
        internal void RefreshConstruction(ConstructionSystem jobs, Matrix4x4 transform, Func<string, WorldSymbolProfileSO> itemArt)
        {
            if (ReferenceEquals(constructionOwner,jobs) && constructionRevision==jobs.Revision && constructionMapping==transform && constructionGroundRevision==groundRevision) return;
            constructionOwner=jobs;constructionRevision=jobs.Revision;constructionMapping=transform;
            constructionGroundRevision=groundRevision;
            constructionPiles.Begin();
            if(constructionStyle)
                foreach(var pile in jobs.SupplySnapshots)
                {
                    if(!pile.IsStockpile)continue;
                    var foot=new Vector2(pile.Cell.X+.5f,pile.Cell.Y);
                    if(constructionStyle.StockpileBase)
                        constructionPiles.Add(constructionStyle.StockpileBase,foot,constructionStyle.PixelSize,.124f,Color.white,transform);
                    DrawMaterials(pile.Inventory,foot+constructionStyle.StockpileMaterialOffset,1,constructionStyle,transform,itemArt);
                }
            foreach (var site in jobs.SiteSnapshots)
            {
                FacilityArtCatalogSO.Entry picture=null;
                if(site.Definition!=null)art.TryGetValue(site.Definition.Id, out picture);
                var style = picture?.ConstructionMaterials ? picture.ConstructionMaterials : constructionStyle;
                if (!style) continue;
                if (site.Boundary.HasValue)
                {
                    var edge = site.Boundary.Value;
                    float pixel = style.PixelSize;
                    bool vertical = edge.Axis == BoundaryAxis.Vertical;
                    var edgeFoot = new Vector2(edge.X + (vertical ? 0 : .5f), edge.Y);
                    if (!site.IsCancelled)
                    {
                        float width = vertical ? pixel * 4 : 1;
                        float height = vertical ? 1 : pixel * 4;
                        DrawConstructionPlan(edgeFoot, width, height, pixel, transform);
                        if (site.WorkDone > 0)
                        {
                            float filled = Mathf.Round((float)(site.WorkDone / site.WorkRequired) * height / pixel) * pixel;
                            if (filled > 0) constructionPiles.AddQuad(edgeFoot + Vector2.up * filled * .5f,
                                new Vector2(width * .5f, 0), new Vector2(0, filled * .5f), .093f, new Color32(133,128,120,255), transform);
                        }
                    }
                    DrawMaterials(site.Delivered, edgeFoot, 1, style, transform, itemArt);
                    continue;
                }
                int minX=0,maxX=0,minY=0,maxY=0;
                if(site.Definition!=null)
                {
                    var shape=site.Definition.ShapeAt(site.Rotation);
                    for(int i=0;i<shape.Count;i++){var p=shape.GetOffset(i);minX=Math.Min(minX,p.X);maxX=Math.Max(maxX,p.X);minY=Math.Min(minY,p.Y);maxY=Math.Max(maxY,p.Y);}
                }
                var foot=new Vector2(site.Cell.X+(minX+maxX+1)*.5f,site.Cell.Y+minY);
                if (picture != null) foot = GroundedFoot(foot, picture);
                if(!site.IsCancelled)
                {
                    float height=Mathf.Max(maxY-minY+1,(picture?.ConstructionHeight ?? 0)+(picture?.MountOffset.y ?? 0));
                    float width=Mathf.Max(maxX-minX+1,picture?.ConstructionWidth ?? 0);
                    if(site.Kind==ConstructionProjectKind.Build && site.WorkDone<=0)
                        DrawConstructionPlan(foot,width,height,style.PixelSize,transform);
                    else
                    {
                        DrawConstructionFrame(foot,width,height,style,transform);
                        if(picture!=null && site.WorkRequired>0)
                            DrawAssembly(foot,picture,style.Reveal(site.WorkDone/site.WorkRequired),transform);
                    }
                }
                DrawMaterials(site.Delivered,foot+style.Offset,maxX-minX+1,style,transform,itemArt);
            }
            constructionPiles.End();
        }
        private void DrawConstructionPlan(Vector2 foot,float width,float height,float pixel,Matrix4x4 transform)
        {
            // Unfilled bounds identify the reservation without depicting delivered wood or built beams.
            var color=new Color32(150,197,207,210);
            float left=Mathf.Round((foot.x-width*.5f)/pixel)*pixel;
            float bottom=Mathf.Round(foot.y/pixel)*pixel;
            width=Mathf.Round(width/pixel)*pixel;height=Mathf.Round(height/pixel)*pixel;
            Line(new Vector2(left+width*.5f,bottom+pixel*.5f),width,pixel);
            Line(new Vector2(left+width*.5f,bottom+height-pixel*.5f),width,pixel);
            Line(new Vector2(left+pixel*.5f,bottom+height*.5f),pixel,height);
            Line(new Vector2(left+width-pixel*.5f,bottom+height*.5f),pixel,height);
            void Line(Vector2 center,float w,float h) => constructionPiles.AddQuad(center,
                new Vector2(w*.5f,0),new Vector2(0,h*.5f),.094f,color,transform);
        }
        private void DrawConstructionFrame(Vector2 foot,float width,float height,ConstructionMaterialStyleSO style,Matrix4x4 transform)
        {
            float pixel=style.PixelSize,bay=style.Beam.rect.width*pixel,tier=style.Post.rect.height*pixel;
            int bays=Mathf.CeilToInt(width/bay),tiers=Mathf.CeilToInt(height/tier);
            float left=foot.x-width*.5f,postInset=style.Post.rect.width*pixel*.5f;
            float ColumnX(int column)=>left+Mathf.Round(width/pixel*column/bays)*pixel;
            for(int column=0;column<=bays;column++)
            {
                float x=Mathf.Clamp(ColumnX(column),left+postInset,left+width-postInset);
                constructionPiles.Add(style.Foot,new Vector2(x,foot.y),pixel,.094f,Color.white,transform);
                for(int row=0;row<tiers;row++)
                    constructionPiles.Add(style.Post,new Vector2(x,foot.y+row*tier),pixel,.095f,Color.white,transform);
            }
            for(int row=1;row<=tiers;row++)
                for(int column=0;column<bays;column++)
                {
                    float x=ColumnX(column),span=ColumnX(column+1)-x;
                    var beam=style.Beam;
                    constructionPiles.AddRegion(beam,new Rect(0,0,span/pixel,beam.rect.height),
                        new Vector2(x,foot.y+row*tier-beam.rect.height*pixel),pixel,.096f,Color.white,transform);
                    var platform=style.Platform;
                    constructionPiles.AddRegion(platform,new Rect(0,0,span/pixel,platform.rect.height),
                        new Vector2(x,foot.y+row*tier-platform.rect.height*pixel),pixel,.124f,Color.white,transform);
                }
        }
        private void DrawAssembly(Vector2 foot,FacilityArtCatalogSO.Entry picture,float reveal,Matrix4x4 transform)
        {
            if(reveal<=0)return;
            float pixel=1/picture.PixelsPerCell;
            float visibleHeight=picture.ConstructionHeight>0?picture.ConstructionHeight/pixel:picture.Body.rect.height-picture.FloorPixel.y;
            float top=reveal>=1?float.MaxValue:picture.FloorPixel.y+Mathf.Floor(visibleHeight*reveal);
            if (picture.Body != picture.Foreground) Add(picture.Body,.10f);
            Add(picture.Foreground,.137f);
            void Add(Sprite sprite,float depth)
            {
                if(!sprite)return;
                var anchor=foot+picture.MountOffset+(sprite.pivot-picture.FloorPixel)*pixel;
                constructionPiles.AddRegion(sprite,new Rect(0,0,sprite.rect.width,Mathf.Min(sprite.rect.height,top)),
                    anchor,pixel,depth,Color.white,transform);
            }
        }
        private void DrawMaterials(InventorySnapshot inventory,Vector2 foot,int width,ConstructionMaterialStyleSO style,
            Matrix4x4 transform,Func<string,WorldSymbolProfileSO> itemArt)
        {
            int columns=Math.Max(1,Mathf.FloorToInt(width/style.Spacing));
            int count=inventory.StackCount;
            for(int i=0;i<count;i++)
            {
                var stack=inventory.GetStack(i);
                var symbol=itemArt?.Invoke(stack.Item);
                var sprite=symbol ? symbol.ReadCarriedSprite(stack.Count) : null;
                if (!sprite) sprite=style.WrappedMaterial;
                if (!sprite) continue;
                int row=i/columns, rowCount=Math.Min(columns,count-row*columns);
                var center=foot+new Vector2((i%columns-(rowCount-1)*.5f)*style.Spacing,row*style.RowHeight);
                constructionPiles.Add(sprite,center,style.PixelSize,.126f+row*.0001f,Color.white,transform);
            }
        }
        internal void Refresh(FacilitySystem system, Matrix4x4 transform, EnvironmentSimulation environment = null, ILiquidQuery water = null,
            Func<string, WorldSymbolProfileSO> itemArt = null, string selected = null, WorldParticleView particles = null)
        {
            bool reset=!ReferenceEquals(system,owner)||mapping!=transform||groundChanged;
            groundChanged=false;
            if(reset) { foreach(var map in maps) map.ClearAllTiles(); slots.Clear();drawn.Clear();occupiedKeys.Clear(); }
            int currentPhase=(int)(system.SimulatedSeconds*6)%4;
            long light = environment?.GetChannelRevision(EnvironmentChannels.Light) ?? -1;
            long smoke = environment != null && environment.TryGetChannel(EnvironmentChannels.Smoke, out _)
                ? environment.GetChannelRevision(EnvironmentChannels.Smoke) : -1;
            long wet = water?.Revision ?? -1;
            long cosmetic = details.HasCosmeticHistory ? (long)system.SimulatedSeconds : -1;
            if(!reset && selectedFacility==selected && !occupantsChanged && layout==system.LayoutRevision && stock==system.StockAndSeatingRevision && operation==system.OperationRevision && phase==currentPhase
                && lightRevision==light && smokeRevision==smoke && waterRevision==wet && cosmeticSecond==cosmetic)
            { flames.Tick(system.SimulatedSeconds,transform,particles);return; }
            lightRevision=light;smokeRevision=smoke;waterRevision=wet;
            cosmeticSecond=cosmetic;
            selectedFacility = selected;
            occupantsChanged = false;
            bool layoutChanged = reset || layout != system.LayoutRevision;
            owner=system;mapping=transform;layout=system.LayoutRevision;stock=system.StockAndSeatingRevision;operation=system.OperationRevision;phase=currentPhase;
            if (layoutChanged)
            {
                contactShadows.Begin();
                seen.Clear();
                foreach (var node in system.Snapshots)
                    if (!node.Ruined && art.ContainsKey(node.Definition.Id)) seen.Add(node.Id);
                // Remove before assigning positions: demolition and replacement can share a cell.
                removed.Clear(); foreach (var pair in slots) if (!seen.Contains(pair.Key)) removed.Add(pair.Key);
                foreach (var id in removed)
                {
                    var key = slots[id];
                    for (int i = 0; i < 4; i++) { maps[i].SetTile(key, null); drawn.Remove((key, i)); }
                    slots.Remove(id); occupiedKeys.Remove(key);
                }
            }
            selectionOutline.Begin();
            details.Begin(mapping,system);
            workpieces.Begin();
            flames.Begin(system);
            foreach(var node in system.Snapshots)
            {
                if(node.Ruined || !art.TryGetValue(node.Definition.Id,out var picture)) continue;
                var foot=Foot(node)+picture.MountOffset;
                flames.Add(node,picture,foot);
                outputItems.Clear();
                system.TryReadProduction(node.Id,out var order);
                var queue = picture.WorkpieceCount>0 ? system.ReadProductionQueue(node.Id) : null;
                int storedIndex=0;
                bool stageVisible=false;
                for(int i=0;i<picture.WorkpieceCount;i++)
                {
                    var profile=picture.Workpiece(i);string recipeKey=picture.WorkpieceKey(i);
                    if(order.RecipeKey==recipeKey && (order.InProgress>0 || order.IsContinuous && node.Progress>0))
                    {
                        stageVisible=true;
                        workpieces.Add(profile.At(node.Progress),foot+picture.DetailOrigin+profile.Offset,profile.PixelSize,.131f,Color.white,mapping);
                    }
                    if (queue != null)
                        for (int q=0; q<queue.Count; q++)
                            if (!queue[q].IsCurrent && queue[q].RecipeKey==recipeKey && queue[q].InProgress>0)
                                workpieces.Add(profile.At(queue[q].StoredProgress),foot+profile.StoredOffset(storedIndex++),profile.PixelSize,.133f,Color.white,mapping);
                    if(system.TryReadStoredProductionPlan(node.Id,recipeKey,out var storedProgress))
                        workpieces.Add(profile.At(storedProgress),foot+profile.StoredOffset(storedIndex++),profile.PixelSize,.133f,Color.white,mapping);
                    foreach(var recipe in node.Definition.ProductionOptions)
                        if(recipe.Key==recipeKey && node.Inventory.Count(recipe.Product)>0 && outputItems.Add(recipe.Product))
                            workpieces.Add(profile.Finished,foot+picture.DetailOrigin+profile.OutputOffset,profile.PixelSize,.132f,Color.white,mapping);
                }
                bool illustrated=stageVisible || outputItems.Count>0;
                details.Add(system,node,picture,foot,environment?.Query,water,itemArt,illustrated);
                if(layoutChanged)contactShadows.Add(mapping,foot,picture.ContactShadowSize,picture.ContactShadowOpacity);
                if (!slots.TryGetValue(node.Id, out var key))
                {
                    var localFoot = mapping.MultiplyPoint3x4(new Vector3(foot.x, foot.y, 0));
                    key = new Vector3Int(Mathf.FloorToInt(localFoot.x), Mathf.FloorToInt(localFoot.y), 0);
                    while (!occupiedKeys.Add(key)) key.z++;
                    slots.Add(node.Id, key);
                }
                bool producing=picture.IsActive(node);
                bool stocked=node.Definition.BuffetTarget>0?node.HasPreparedServings:node.Inventory.Total>0 || node.FluidUnits>0;
                var cover = picture.OccupiedForeground && occupants.Contains(node.Id) ? picture.OccupiedForeground : picture.Foreground;
                Draw(0,picture.Body != cover ? picture.Body : null,0); Draw(1,picture.ShowStoredItems && stocked && !illustrated ? picture.Contents:null,0);
                Draw(2,producing && !illustrated && !picture.Flame?picture.Activity:null,phase==1?picture.ActivityLiftPixels:0);
                Draw(3,cover,0);
                void Draw(int layer,Sprite sprite,int offsetY)
                {
                    // Dilate every authored layer by one source pixel behind the complete facility.
                    // The normal layers hide internal seams and keep occupants in front of the outline.
                    if(sprite && node.Id==selectedFacility)
                    {
                        float pixel=1/picture.PixelsPerCell;
                        var anchor=foot+(sprite.pivot-picture.FloorPixel+new Vector2(0,offsetY))*pixel;
                        for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++)
                            if(x!=0 || y!=0)
                                selectionOutline.Add(sprite,anchor+new Vector2(x,y)*pixel,pixel,.099f,
                                    new Color32(255,232,151,255),mapping);
                    }
                    var cacheKey=(key,layer);
                    if(!sprite) { if(drawn.Remove(cacheKey)) maps[layer].SetTile(key,null); return; }
                    if(!tiles.TryGetValue(sprite,out var tile)) { tile=ScriptableObject.CreateInstance<Tile>();tile.sprite=sprite;tile.flags=TileFlags.None;tile.colliderType=Tile.ColliderType.None;tiles.Add(sprite,tile); }
                    // Facility users sit between the back and cover. People on the walkway
                    // remain in front of both, including a clinician beside an occupied bed.
                    float depth = layer == 3 ? .137f + picture.DepthOffset : .10f + layer * .01f + picture.DepthOffset;
                    var pivot=(sprite.pivot-picture.FloorPixel+new Vector2(0,offsetY))/picture.PixelsPerCell;
                    var matrix=Matrix4x4.Translate(-(Vector3)key)*mapping*Matrix4x4.TRS(new Vector3(foot.x+pivot.x,foot.y+pivot.y,depth),Quaternion.identity,Vector3.one*(sprite.pixelsPerUnit/picture.PixelsPerCell));
                    if(drawn.TryGetValue(cacheKey,out var previous)&&previous.tile==tile&&previous.transform==matrix)return;
                    // Bound only the local sprite overhang, not the distance from a synthetic index to the facility.
                    var bounds = sprite.bounds; var padding = renderers[layer].chunkCullingBounds;
                    for (int corner = 0; corner < 4; corner++)
                    {
                        var point = matrix.MultiplyPoint3x4(new Vector3((corner & 1) == 0 ? bounds.min.x : bounds.max.x,
                            (corner & 2) == 0 ? bounds.min.y : bounds.max.y, 0));
                        padding = Vector3.Max(padding, new Vector3(Mathf.Abs(point.x), Mathf.Abs(point.y), Mathf.Abs(point.z)));
                    }
                    if (renderers[layer].chunkCullingBounds != padding) renderers[layer].chunkCullingBounds = padding;
                    var change=new TileChangeData(key,tile,Color.white,matrix);maps[layer].SetTile(change,true);drawn[cacheKey]=change;
                }
            }
            if(layoutChanged)contactShadows.End();
            selectionOutline.End();
            details.End();
            workpieces.End();
            flames.End();flames.Tick(system.SimulatedSeconds,mapping,particles);
            cosmeticSecond=details.HasCosmeticHistory ? (long)system.SimulatedSeconds : -1;
        }
        public void Dispose() { flames.Dispose();selectionOutline.Dispose();workpieces.Dispose();constructionPiles.Dispose();details.Dispose();contactShadows.Dispose();UnityEngine.Object.Destroy(root);UnityEngine.Object.Destroy(material);foreach(var tile in tiles.Values)UnityEngine.Object.Destroy(tile); }
    }
}
