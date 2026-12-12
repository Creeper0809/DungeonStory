using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Liquids;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Tilemaps;

namespace DungeonStory.World.Presentation
{
    // Small decorative plants follow the current ground. Harvestable trees remain in GroundHarvestView.
    internal sealed class SurfaceSceneryView : IDisposable
    {
        private readonly Spatial.Grid grid;
        private readonly ILiquidQuery liquid;
        private readonly WorldSiteArtSO art;
        private readonly GridCoordinates coordinates;
        private readonly GameObject root;
        private readonly Material material;
        private readonly Tilemap map;
        private readonly Dictionary<Sprite, Tile> tiles = new();
        private readonly int[] surfaceRows;
        private readonly TileChangeData[] drawn;
        private long revision = -1;
        private readonly bool[] changedColumns;
        private bool hasChangedColumns;
        private long liquidRevision = -1;

        internal SurfaceSceneryView(Transform parent, Spatial.Grid grid, GridCoordinates coordinates, WorldSiteArtSO art, ILiquidQuery liquid)
        {
            this.grid=grid; this.coordinates=coordinates; this.art=art; this.liquid=liquid;
            changedColumns=new bool[grid.Width]; surfaceRows=new int[grid.Width]; drawn=new TileChangeData[grid.Width];
            root=new GameObject("Surface scenery",typeof(UnityEngine.Grid)); root.transform.SetParent(parent,false);
            var child=new GameObject("Meadow and shore props",typeof(Tilemap),typeof(TilemapRenderer)); child.transform.SetParent(root.transform,false);
            root.layer=child.layer=parent.gameObject.layer;
            map=child.GetComponent<Tilemap>(); map.tileAnchor=Vector3.zero;
            var renderer=child.GetComponent<TilemapRenderer>(); renderer.mode=TilemapRenderer.Mode.SRPBatch;
            material=new Material(art.Material) { shader=Resources.Load<Shader>("LocalWorldSprite") };
            renderer.sharedMaterial=material; renderer.sortingOrder=2;
            Refresh();
        }
        internal void MarkChange(GridChange change)
        {
            if(change.Revision!=revision+1) return; // A gap forces a full refresh.
            revision=change.Revision;
            for(int i=0;i<change.Cells.Count;i++) Mark(change.Cells[i].Cell.X);
            for(int i=0;i<change.Boundaries.Count;i++)
            {
                var edge=change.Boundaries[i];
                if(edge.Edge.Axis==BoundaryAxis.Horizontal && edge.Before.IsSolid!=edge.After.IsSolid) Mark(edge.Edge.X);
            }
            var placement=change.Placement;
            if(placement!=null)
                for(int i=0;i<placement.Footprint.Count;i++) Mark(placement.GetCell(i).X);
        }
        private void Mark(int column)
        {
            if(column<=0 || column>=grid.Width-1) return;
            changedColumns[column]=true;
            hasChangedColumns=true;
        }
        internal void Refresh()
        {
            long currentLiquidRevision=liquid?.Revision ?? 0;
            bool full=revision!=grid.Revision;
            bool waterChanged=liquidRevision!=currentLiquidRevision;
            if(!full && !hasChangedColumns && !waterChanged) return;
            hasChangedColumns=false;
            revision=grid.Revision; liquidRevision=currentLiquidRevision;
            if(art.NativePixelsPerCell<=0) return;
            var transform=map.transform.worldToLocalMatrix*coordinates.CellToWorld;
            for(int x=1;x<grid.Width-1;x++)
            {
                if(full || changedColumns[x])
                {
                    changedColumns[x]=false;
                    surfaceRows[x]=FindSurface(x);
                }
                else if(!waterChanged) continue;
                int y=surfaceRows[x];
                var cell=new CellCoord(x,y);
                if(y<0 || (liquid!=null && liquid.DepthAt(cell)>.08f)) { Clear(x); continue; }
                uint hash=unchecked((uint)(x*73856093^y*19349663)); hash^=hash>>13; hash*=1274126177u;
                bool bank=false;
                if(liquid!=null)
                    for(int dx=-2;dx<=2;dx++) for(int dy=-2;dy<=0;dy++)
                    {
                        var nearby=new CellCoord(x+dx,y+dy);
                        if(grid.Contains(nearby) && liquid.DepthAt(nearby)>.15f) bank=true;
                    }
                int count=art.SceneryCount(bank);
                if(count==0 || (hash&1023)/1024f > (bank ? .85f : art.SceneryDensity)) { Clear(x); continue; }
                var sprite=art.ScenerySprite(bank,(int)((hash>>10)%(uint)count));
                if(!sprite) throw new InvalidOperationException("Missing surface scenery sprite on "+art.name);
                if(!tiles.TryGetValue(sprite,out var tile))
                { tile=ScriptableObject.CreateInstance<Tile>(); tile.sprite=sprite; tile.colliderType=Tile.ColliderType.None;tile.flags=TileFlags.None;tiles.Add(sprite,tile); }
                float scale=sprite.pixelsPerUnit/art.NativePixelsPerCell;
                var key=new Vector3Int(x,y,0);
                var point=new Vector3(x+.5f,y+art.FloorWalkOffset,-.06f);
                var pose=Matrix4x4.Translate(-(Vector3)key)*transform*Matrix4x4.TRS(point,Quaternion.identity,new Vector3(scale,scale,1));
                var previous=drawn[x];
                if(previous.tile==tile && previous.position==key && previous.transform==pose) continue;
                if(previous.tile && previous.position!=key) Clear(x);
                var change=new TileChangeData(key,tile,Color.white,pose);
                map.SetTile(change,true); drawn[x]=change;
            }
        }
        private int FindSurface(int x)
        {
            int y=grid.Height-1;
            while(y>0 && (!grid.TryGetCell(new CellCoord(x,y-1),out var below) || below.Area!=CellArea.Blocked)) y--;
            var cell=new CellCoord(x,y);
            return y>0 && grid.TryGetCell(cell,out var ground) && ground.Area==CellArea.Exterior &&
                grid.TryGetCell(new CellCoord(x,y-1),out var support) && support.IsNaturalTerrain &&
                grid.GetPlacements(cell).Count==0 && !grid.GetBoundary(new BoundaryCoord(x,y,BoundaryAxis.Horizontal)).IsSolid ? y : -1;
        }
        private void Clear(int x)
        {
            if(!drawn[x].tile) return;
            map.SetTile(drawn[x].position,null); drawn[x]=default;
        }
        public void Dispose()
        { UnityEngine.Object.Destroy(root); UnityEngine.Object.Destroy(material);foreach(var tile in tiles.Values) UnityEngine.Object.Destroy(tile);tiles.Clear(); }
    }
}
