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
        private readonly ProjectedSilhouetteBatch projectedShadows;
        private readonly FacilityDetailBatch details;
        private readonly FacilityFlameView flames;
        private readonly FishingCastView fishing;
        private readonly WindowCutoutBatch windowCutouts;
        private readonly ItemSpriteBatch workpieces, constructionPiles, constructionPlans, selectionOutline;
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
        private string hiddenFacility;
        private bool visibilityChanged;
        internal void HideFacility(string id)
        {
            if (hiddenFacility == id) return;
            hiddenFacility = id; visibilityChanged = true;
        }
        internal bool TryReadFractureArt(in FacilitySnapshot node, out FacilityArtCatalogSO.Entry picture, out Vector2 foot)
        {
            foot = default;
            if (!art.TryGetValue(node.Definition.Id, out picture)) return false;
            foot = Foot(node) + picture.MountOffset;
            return true;
        }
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
            projectedShadows = new ProjectedSilhouetteBatch(root.transform,"Furniture projected silhouettes");
            details = new FacilityDetailBatch(root.transform);
            flames = new FacilityFlameView(root.transform);
            fishing = new FishingCastView(root.transform);
            windowCutouts = new WindowCutoutBatch(root.transform);
            selectionOutline = new ItemSpriteBatch(root.transform,"Selected facility outline",silhouette:true);
            workpieces = new ItemSpriteBatch(root.transform,"Production workpieces");
            constructionPiles = new ItemSpriteBatch(root.transform,"Delivered construction materials");
            // Draw after harvestable scenery, while respecting the depth of people and supplied materials.
            constructionPlans = new ItemSpriteBatch(root.transform, "Construction plans", "ConstructionPlan", sortingOrder: 3);
            material = new Material(Resources.Load<Shader>("LayeredCharacter")) { name = "Facility pixel atlas" };
            material.SetFloat("_SurfaceLighting", 1);
            material.EnableKeyword("DUNGEON_FACILITY_FRAME");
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
        internal bool HasFishingRod(string definition) =>
            art.TryGetValue(definition, out var entry) && entry.FishingFloat;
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
        private Vector2 Foot(in FacilitySnapshot node) =>
            Foot(node.Definition.Id, node.Cell, node.Definition.ShapeAt(node.Rotation));

        private Vector2 Foot(string id, CellCoord cell, Footprint shape)
        {
            int minX=0,maxX=0,minY=0;
            for(int s=0;s<shape.Count;s++){var p=shape.GetOffset(s);minX=Math.Min(minX,p.X);maxX=Math.Max(maxX,p.X);minY=Math.Min(minY,p.Y);}
            var foot = new Vector2(cell.X+(minX+maxX+1)*.5f,cell.Y+minY);
            return art.TryGetValue(id, out var picture) ? GroundedFoot(foot, picture) : foot;
        }
        internal FacilityArtCatalogSO.Entry PlacementArt(string id, CellCoord cell, Footprint shape, out Vector2 foot)
        {
            foot = Foot(id, cell, shape);
            art.TryGetValue(id, out var picture);
            return picture;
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
            constructionPlans.Begin();
            if(constructionStyle)
                foreach(var pile in jobs.SupplySnapshots)
                {
                    if(!pile.IsStockpile)continue;
                    var foot=new Vector2(pile.Cell.X+.5f,pile.Cell.Y);
                    if(ground != null && groundArt)
                        foot.y += DungeonTerrainView.WalkingOffset(ground, groundArt, foot.x, foot.y) * groundAspect;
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
            constructionPlans.End();
        }
        private void DrawConstructionPlan(Vector2 foot,float width,float height,float pixel,Matrix4x4 transform)
        {
            var origin = new Vector2(Mathf.Round((foot.x - width * .5f) / pixel), Mathf.Round(foot.y / pixel)) * pixel;
            var size = new Vector2(Mathf.Round(width / pixel), Mathf.Round(height / pixel));
            constructionPlans.AddPixelRect(origin, size, pixel, .11f, transform);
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
            Func<string, WorldSymbolProfileSO> itemArt = null, string selected = null, WorldParticleView particles = null,
            GroundResourceField banks = null, DungeonWaterView surface = null)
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
            if(!reset && !visibilityChanged && selectedFacility==selected && !occupantsChanged && layout==system.LayoutRevision && stock==system.StockAndSeatingRevision && operation==system.OperationRevision && phase==currentPhase
                && lightRevision==light && smokeRevision==smoke && waterRevision==wet && cosmeticSecond==cosmetic)
            { flames.Tick(system.SimulatedSeconds,transform,particles); fishing.Tick(system.SimulatedSeconds, transform, surface); return; }
            lightRevision=light;smokeRevision=smoke;waterRevision=wet;
            cosmeticSecond=cosmetic;
            selectedFacility = selected;
            occupantsChanged = false;
            bool layoutChanged = reset || visibilityChanged || layout != system.LayoutRevision;
            visibilityChanged = false;
            owner=system;mapping=transform;layout=system.LayoutRevision;stock=system.StockAndSeatingRevision;operation=system.OperationRevision;phase=currentPhase;
            if (layoutChanged)
            {
                contactShadows.Begin();
                windowCutouts.Begin();
                seen.Clear();
                foreach (var node in system.Snapshots)
                    if (!node.Ruined && node.Id != hiddenFacility && art.ContainsKey(node.Definition.Id)) seen.Add(node.Id);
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
            projectedShadows.Begin(mapping);
            details.Begin(mapping,system);
            workpieces.Begin();
            flames.Begin(system);
            fishing.Begin(system);
            foreach(var node in system.Snapshots)
            {
                if(node.Ruined || node.Id == hiddenFacility || !art.TryGetValue(node.Definition.Id,out var picture)) continue;
                var foot=Foot(node)+picture.MountOffset;
                flames.Add(node,picture,foot);
                outputItems.Clear();
                system.TryReadProduction(node.Id,out var order);
                int direction = 1;
                if (picture.FishingFloat && banks != null &&
                    system.TryReadProductionBank(node.Id, out var stand, out _) &&
                    banks.TryReadBankWater(stand, out var edge))
                {
                    direction = Math.Sign(edge.X - stand.X);
                    if (surface != null && node.Operational && node.Progress > 0 && node.OperatingFraction > 0 &&
                        !string.IsNullOrEmpty(order.RecipeKey) &&
                        system.TryReadProductionReadiness(node.Id, order.RecipeKey, out var state) && state.Kind == ProductionReadinessKind.Working)
                    {
                        var options = node.Definition.ProductionOptions;
                        for (int i = 0; i < options.Count; i++)
                            if (options[i].Key == order.RecipeKey)
                            {
                                fishing.Add(node, picture, foot, direction, surface.CastTarget(edge, direction), options[i].Seconds);
                                break;
                            }
                    }
                }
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
                if(layoutChanged)
                {
                    contactShadows.Add(mapping,foot,picture.ContactShadowSize,picture.ContactShadowOpacity);
                    if(picture.WallCutoutPixels.width>0 && picture.WallCutoutPixels.height>0)
                        windowCutouts.Add(mapping,foot,picture);
                }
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
                // Only the frame layers carry palette selectors. Stock, workpieces and effects retain their authored colors.
                var frame = node.Definition.FrameStyle switch
                {
                    FacilityFrameStyle.Masonry => Color.red,
                    FacilityFrameStyle.Metal => Color.blue,
                    _ => Color.white
                };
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
                        var outlineMapping = mapping;
                        if (direction < 0)
                            outlineMapping *= Matrix4x4.TRS(new Vector3(2 * foot.x, 0, 0), Quaternion.identity, new Vector3(-1, 1, 1));
                        var anchor=foot+(sprite.pivot-picture.FloorPixel+new Vector2(0,offsetY))*pixel;
                        for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++)
                            if(x!=0 || y!=0)
                                selectionOutline.Add(sprite,anchor+new Vector2(x,y)*pixel,pixel,.099f,
                                    new Color32(255,232,151,255),outlineMapping);
                    }
                    var cacheKey=(key,layer);
                    if(!sprite) { if(drawn.Remove(cacheKey)) maps[layer].SetTile(key,null); return; }
                    if(!tiles.TryGetValue(sprite,out var tile)) { tile=ScriptableObject.CreateInstance<Tile>();tile.sprite=sprite;tile.flags=TileFlags.None;tile.colliderType=Tile.ColliderType.None;tiles.Add(sprite,tile); }
                    // Facility users sit between the back and cover. People on the walkway
                    // remain in front of both, including a clinician beside an occupied bed.
                    float depth = layer == 3 ? .137f + picture.DepthOffset : .10f + layer * .01f + picture.DepthOffset;
                    var pivot=(sprite.pivot-picture.FloorPixel+new Vector2(0,offsetY))/picture.PixelsPerCell;
                    pivot.x *= direction;
                    var scale = new Vector3(direction, 1, 1) * (sprite.pixelsPerUnit / picture.PixelsPerCell);
                    projectedShadows.AddSprite(sprite,foot+pivot,scale,foot);
                    var matrix=Matrix4x4.Translate(-(Vector3)key)*mapping*Matrix4x4.TRS(new Vector3(foot.x+pivot.x,foot.y+pivot.y,depth),Quaternion.identity,scale);
                    var tint = layer == 0 || layer == 3 ? frame : Color.white;
                    if (drawn.TryGetValue(cacheKey, out var previous) && previous.tile == tile &&
                        previous.transform == matrix && previous.color == tint) return;
                    // Bound only the local sprite overhang, not the distance from a synthetic index to the facility.
                    var bounds = sprite.bounds; var padding = renderers[layer].chunkCullingBounds;
                    for (int corner = 0; corner < 4; corner++)
                    {
                        var point = matrix.MultiplyPoint3x4(new Vector3((corner & 1) == 0 ? bounds.min.x : bounds.max.x,
                            (corner & 2) == 0 ? bounds.min.y : bounds.max.y, 0));
                        padding = Vector3.Max(padding, new Vector3(Mathf.Abs(point.x), Mathf.Abs(point.y), Mathf.Abs(point.z)));
                    }
                    if (renderers[layer].chunkCullingBounds != padding) renderers[layer].chunkCullingBounds = padding;
                    var change=new TileChangeData(key,tile,tint,matrix);maps[layer].SetTile(change,true);drawn[cacheKey]=change;
                }
            }
            if(layoutChanged){contactShadows.End();windowCutouts.End();}
            projectedShadows.End();
            selectionOutline.End();
            details.End();
            workpieces.End();
            flames.End();flames.Tick(system.SimulatedSeconds,mapping,particles);
            fishing.Tick(system.SimulatedSeconds, mapping, surface);
            cosmeticSecond=details.HasCosmeticHistory ? (long)system.SimulatedSeconds : -1;
        }
        public void Dispose() { windowCutouts.Dispose();flames.Dispose();fishing.Dispose();selectionOutline.Dispose();workpieces.Dispose();constructionPiles.Dispose();constructionPlans.Dispose();details.Dispose();contactShadows.Dispose();projectedShadows.Dispose();UnityEngine.Object.Destroy(root);UnityEngine.Object.Destroy(material);foreach(var tile in tiles.Values)UnityEngine.Object.Destroy(tile); }

        private sealed class WindowCutoutBatch : IDisposable
        {
            private readonly GameObject cutoutObj, sheenObj;
            private readonly Mesh cutoutMesh, sheenMesh;
            private readonly Material cutoutMaterial, sheenMaterial;
            private readonly List<Vector3> cutoutVerts = new(), sheenVerts = new();
            private readonly List<Vector2> sheenUvs = new();
            private readonly List<Color32> sheenColors = new();
            private readonly List<int> cutoutTris = new(), sheenTris = new();

            internal WindowCutoutBatch(Transform parent)
            {
                cutoutMesh = new Mesh { name = "Window wall cutouts" };
                cutoutMesh.MarkDynamic();
                cutoutObj = new GameObject("Window wall cutouts", typeof(MeshFilter), typeof(MeshRenderer));
                cutoutObj.transform.SetParent(parent, false);
                cutoutObj.GetComponent<MeshFilter>().sharedMesh = cutoutMesh;
                var cutoutShader = Resources.Load<Shader>("WindowWallCutout");
                if (cutoutShader)
                {
                    cutoutMaterial = new Material(cutoutShader) { name = "Window wall cutout stencil" };
                    var r = cutoutObj.GetComponent<MeshRenderer>();
                    r.sharedMaterial = cutoutMaterial;
                    r.sortingOrder = -1;
                }

                sheenMesh = new Mesh { name = "Window glass sheen" };
                sheenMesh.MarkDynamic();
                sheenObj = new GameObject("Window glass sheen", typeof(MeshFilter), typeof(MeshRenderer));
                sheenObj.transform.SetParent(parent, false);
                sheenObj.GetComponent<MeshFilter>().sharedMesh = sheenMesh;
                var sheenShader = Resources.Load<Shader>("WindowGlassSheen");
                if (sheenShader)
                {
                    sheenMaterial = new Material(sheenShader) { name = "Window glass sheen" };
                    var r = sheenObj.GetComponent<MeshRenderer>();
                    r.sharedMaterial = sheenMaterial;
                    r.sortingOrder = 1;
                }
            }

            internal void Begin()
            {
                cutoutVerts.Clear(); cutoutTris.Clear();
                sheenVerts.Clear(); sheenUvs.Clear(); sheenColors.Clear(); sheenTris.Clear();
            }

            internal void Add(Matrix4x4 mapping, Vector2 foot, FacilityArtCatalogSO.Entry picture)
            {
                if (!cutoutMaterial) return;
                var rect = picture.WallCutoutPixels;
                float inv = 1f / picture.PixelsPerCell;
                float x0 = foot.x + (rect.xMin - picture.FloorPixel.x) * inv;
                float x1 = foot.x + (rect.xMax - picture.FloorPixel.x) * inv;
                float y0 = foot.y + (rect.yMin - picture.FloorPixel.y) * inv;
                float y1 = foot.y + (rect.yMax - picture.FloorPixel.y) * inv;
                const float sheenDepth = 0.05f;
                var tint = new Color32(255, 255, 255, 255);

                if (picture.WallCutoutArch && rect.width > 0 && rect.height > rect.width * 0.5f)
                {
                    float rx = (x1 - x0) * 0.5f;
                    float ry = (rect.width * 0.5f) * inv;
                    float cx = (x0 + x1) * 0.5f;
                    float archCy = y1 - ry;
                    // Rectangular lower portion
                    EmitQuad(mapping, x0, y0, x1, archCy, 0f, (archCy - y0) / (y1 - y0), sheenDepth, tint);
                    // Semicircular arch fan
                    const int segs = 10;
                    int cCut = cutoutVerts.Count;
                    int cSh = sheenVerts.Count;
                    cutoutVerts.Add(mapping.MultiplyPoint3x4(new Vector3(cx, archCy, 0f)));
                    sheenVerts.Add(mapping.MultiplyPoint3x4(new Vector3(cx, archCy, sheenDepth)));
                    sheenUvs.Add(new Vector2(0.5f, (archCy - y0) / (y1 - y0)));
                    sheenColors.Add(tint);
                    for (int i = 0; i <= segs; i++)
                    {
                        float ang = Mathf.PI * i / segs;
                        float px = cx + Mathf.Cos(ang) * rx;
                        float py = archCy + Mathf.Sin(ang) * ry;
                        cutoutVerts.Add(mapping.MultiplyPoint3x4(new Vector3(px, py, 0f)));
                        sheenVerts.Add(mapping.MultiplyPoint3x4(new Vector3(px, py, sheenDepth)));
                        sheenUvs.Add(new Vector2((px - x0) / (x1 - x0), (py - y0) / (y1 - y0)));
                        sheenColors.Add(tint);
                        if (i > 0)
                        {
                            cutoutTris.Add(cCut); cutoutTris.Add(cCut + i); cutoutTris.Add(cCut + i + 1);
                            sheenTris.Add(cSh); sheenTris.Add(cSh + i); sheenTris.Add(cSh + i + 1);
                        }
                    }
                    return;
                }
                EmitQuad(mapping, x0, y0, x1, y1, 0f, 1f, sheenDepth, tint);
            }

            private void EmitQuad(Matrix4x4 mapping, float x0, float y0, float x1, float y1, float v0, float v1, float sheenDepth, Color32 tint)
            {
                int vc = cutoutVerts.Count;
                cutoutVerts.Add(mapping.MultiplyPoint3x4(new Vector3(x0, y0, 0f)));
                cutoutVerts.Add(mapping.MultiplyPoint3x4(new Vector3(x1, y0, 0f)));
                cutoutVerts.Add(mapping.MultiplyPoint3x4(new Vector3(x1, y1, 0f)));
                cutoutVerts.Add(mapping.MultiplyPoint3x4(new Vector3(x0, y1, 0f)));
                cutoutTris.Add(vc); cutoutTris.Add(vc + 1); cutoutTris.Add(vc + 2);
                cutoutTris.Add(vc); cutoutTris.Add(vc + 2); cutoutTris.Add(vc + 3);

                int vs = sheenVerts.Count;
                sheenVerts.Add(mapping.MultiplyPoint3x4(new Vector3(x0, y0, sheenDepth)));
                sheenVerts.Add(mapping.MultiplyPoint3x4(new Vector3(x1, y0, sheenDepth)));
                sheenVerts.Add(mapping.MultiplyPoint3x4(new Vector3(x1, y1, sheenDepth)));
                sheenVerts.Add(mapping.MultiplyPoint3x4(new Vector3(x0, y1, sheenDepth)));
                sheenUvs.Add(new Vector2(0f, v0));
                sheenUvs.Add(new Vector2(1f, v0));
                sheenUvs.Add(new Vector2(1f, v1));
                sheenUvs.Add(new Vector2(0f, v1));
                sheenColors.Add(tint); sheenColors.Add(tint); sheenColors.Add(tint); sheenColors.Add(tint);
                sheenTris.Add(vs); sheenTris.Add(vs + 1); sheenTris.Add(vs + 2);
                sheenTris.Add(vs); sheenTris.Add(vs + 2); sheenTris.Add(vs + 3);
            }

            internal void End()
            {
                cutoutMesh.Clear();
                if (cutoutVerts.Count > 0)
                {
                    cutoutMesh.SetVertices(cutoutVerts);
                    cutoutMesh.SetTriangles(cutoutTris, 0);
                    cutoutMesh.RecalculateBounds();
                }
                sheenMesh.Clear();
                if (sheenVerts.Count > 0)
                {
                    sheenMesh.SetVertices(sheenVerts);
                    sheenMesh.SetUVs(0, sheenUvs);
                    sheenMesh.SetColors(sheenColors);
                    sheenMesh.SetTriangles(sheenTris, 0);
                    sheenMesh.RecalculateBounds();
                }
            }

            public void Dispose()
            {
                UnityEngine.Object.Destroy(cutoutMesh);
                UnityEngine.Object.Destroy(sheenMesh);
                if (cutoutMaterial) UnityEngine.Object.Destroy(cutoutMaterial);
                if (sheenMaterial) UnityEngine.Object.Destroy(sheenMaterial);
                UnityEngine.Object.Destroy(cutoutObj);
                UnityEngine.Object.Destroy(sheenObj);
            }
        }
    }
}
