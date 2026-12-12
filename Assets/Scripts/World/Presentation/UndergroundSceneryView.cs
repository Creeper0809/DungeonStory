using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Exploration;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;
namespace DungeonStory.World.Presentation
{
    // Display-only details. A page belongs to a chunk/texture, never to an individual prop.
    internal sealed class UndergroundSceneryView : IDisposable
    {
        private const int Size=LocalExploration.ChunkSize;
        private readonly GridWorld world;
        private readonly GridCoordinates coordinates;
        private readonly WorldSiteArtSO art;
        private readonly UndergroundSceneryProfileSO profile;
        private readonly GameObject root;
        private readonly Chunk[] chunks;
        private readonly int columns;
        private long terrainRevision=-1, placementRevision=-1, groundRevision=-1, liquidRevision=-1, knowledgeRevision=-1, navigationRevision=-1;
        private sealed class Chunk
        {
            internal readonly byte[] State=new byte[Size*Size];
            internal readonly Dictionary<Texture,Page> Pages=new();
            internal long Revision=-1;
            internal bool HasWaterSensitiveCells;
        }
        private sealed class Page : IDisposable
        {
            internal readonly GameObject Root;
            internal readonly Mesh Mesh;
            internal readonly Material Material;
            internal readonly List<Vector3> Vertices=new();
            internal readonly List<Vector2> Uvs=new();
            internal readonly List<Vector3> LightPositions=new();
            internal readonly List<Color32> Colors=new();
            internal readonly List<int> Indices=new();
            internal Page(Transform parent,Texture texture,WorldSiteArtSO art)
            {
                Root=new GameObject("Underground scenery page") { layer=parent.gameObject.layer };
                Root.transform.SetParent(parent,false);
                Mesh=new Mesh { name="Underground scenery chunk" }; Mesh.MarkDynamic();
                Root.AddComponent<MeshFilter>().sharedMesh=Mesh;
                Material=new Material(Resources.Load<Shader>("UndergroundScenery")) { mainTexture=texture };
                var renderer=Root.AddComponent<MeshRenderer>(); renderer.sharedMaterial=Material; renderer.sortingOrder=2;
                renderer.shadowCastingMode=ShadowCastingMode.Off; renderer.receiveShadows=false;
            }
            internal void Clear() { Vertices.Clear(); Uvs.Clear(); LightPositions.Clear(); Colors.Clear(); Indices.Clear(); }
            internal void Upload() { Mesh.Clear(); Mesh.SetVertices(Vertices); Mesh.SetUVs(0,Uvs); Mesh.SetUVs(1,LightPositions); Mesh.SetColors(Colors); Mesh.SetTriangles(Indices,0); Mesh.RecalculateBounds(); }
            public void Dispose() { UnityEngine.Object.Destroy(Root); UnityEngine.Object.Destroy(Mesh); UnityEngine.Object.Destroy(Material); }
        }
        internal UndergroundSceneryView(Transform parent,GridWorld world,GridCoordinates coordinates,WorldSiteArtSO art)
        {
            this.world=world; this.coordinates=coordinates; this.art=WorldSiteArtSO.Resolve(art); profile=this.art.UndergroundScenery;
            root=new GameObject("Underground scenery") { layer=parent.gameObject.layer }; root.transform.SetParent(parent,false);
            columns=(world.Grid.Width+Size-1)/Size;
            chunks=new Chunk[columns*((world.Grid.Height+Size-1)/Size)];
            for(int i=0;i<chunks.Length;i++) chunks[i]=new Chunk();
            Refresh();
        }
        internal void Refresh()
        {
            var knowledge=world.Exploration;
            if(!profile || knowledge==null) { root.SetActive(false); return; }
            root.SetActive(true);
            long liquid=world.Liquids?.Revision ?? 0;
            bool terrainChanged=terrainRevision!=world.Grid.TerrainRevision || placementRevision!=world.Grid.PlacementRevision ||
                groundRevision!=world.Construction.Ground.Revision || navigationRevision!=world.Navigation.Revision, waterChanged=liquidRevision!=liquid;
            if(!terrainChanged && !waterChanged && knowledgeRevision==knowledge.Revision) return;
            terrainRevision=world.Grid.TerrainRevision; placementRevision=world.Grid.PlacementRevision;
            groundRevision=world.Construction.Ground.Revision; liquidRevision=liquid; knowledgeRevision=knowledge.Revision;
            navigationRevision=world.Navigation.Revision;
            for(int index=0;index<chunks.Length;index++)
            {
                var chunk=chunks[index]; int x0=index%columns*Size,y0=index/columns*Size;
                int cx=index%columns,cy=index/columns;
                long current=knowledge.ReadChunkRevision(cx,cy);
                // Wetness also samples visible neighbours up to one cell across a chunk edge.
                if(chunk.HasWaterSensitiveCells && world.Liquids!=null)
                    for(int dy=-1;dy<=1;dy++) for(int dx=-1;dx<=1;dx++)
                        current=Math.Max(current,knowledge.ReadChunkRevision(cx+dx,cy+dy));
                if(!terrainChanged && chunk.Revision==current && !(waterChanged && chunk.HasWaterSensitiveCells)) continue;
                chunk.HasWaterSensitiveCells=false;
                chunk.Revision=current; bool changed=false;
                for(int row=0;row<Size && y0+row<world.Grid.Height;row++)
                for(int col=0;col<Size && x0+col<world.Grid.Width;col++)
                {
                    int slot=row*Size+col; var cell=new CellCoord(x0+col,y0+row);
                    byte state=ReadState(cell, chunk);
                    if(chunk.State[slot]==state) continue;
                    chunk.State[slot]=state; changed=true;
                }
                if(!changed) continue;
                foreach(var page in chunk.Pages.Values) page.Clear();
                for(int row=0;row<Size && y0+row<world.Grid.Height;row++)
                for(int col=0;col<Size && x0+col<world.Grid.Width;col++)
                {
                    byte state=chunk.State[row*Size+col]; if(state==0) continue;
                    var cell=new CellCoord(x0+col,y0+row); uint hash=Hash(cell); bool wet=(state&4)!=0;
                    float x=cell.X+.5f+((hash>>24)/255f-.5f)*.3f;
                    float floor=cell.Y+art.FloorWalkOffset*coordinates.CellWidth/coordinates.CellHeight;
                    if((state&1)!=0)
                    {
                        if(profile.PlacesGravel(hash)) Draw(chunk,profile.Gravel(hash>>8),x,floor,profile.RockTint,cell.Y+.5f,false);
                        if(profile.PlacesMoss(wet,hash*2654435761u)) Draw(chunk,profile.Moss(wet,hash>>12),x,floor,profile.MossTint(wet),cell.Y+.5f,false);
                    }
                    if((state&2)!=0 && profile.PlacesCeiling(hash*2246822519u))
                        Draw(chunk,profile.Ceiling(hash>>16),x,cell.Y+1,profile.RockTint,cell.Y+.5f,true);
                }
                foreach(var page in chunk.Pages.Values) page.Upload();
            }
        }
        private byte ReadState(CellCoord cell, Chunk chunk)
        {
            // Do not read live terrain/water/occupancy behind the knowledge mask.
            if(world.Exploration.Read(cell)!=CellKnowledge.Visible || !world.Grid.TryGetCell(cell,out var data) ||
                data.Area!=CellArea.Interior || (!data.IsNaturalCavity && !data.IsExcavated) ||
                world.Grid.GetPlacements(cell).Count!=0 || world.Construction.Ground.TryReadNode(cell,out _)) return 0;
            // Remember dry and submerged candidates alike so receding water restores a hidden floor.
            chunk.HasWaterSensitiveCells=true;
            bool submerged=world.Liquids!=null && world.Liquids.DepthAt(cell)>profile.WetDepth;
            byte result=0;
            if(!submerged && !world.Navigation.HasSlopeAt(cell) && world.Grid.TryGetCell(new CellCoord(cell.X,cell.Y-1),out var floor) && floor.Area==CellArea.Blocked)
                result|=1;
            if(world.Grid.TryGetCell(new CellCoord(cell.X,cell.Y+1),out var ceiling) && ceiling.Area==CellArea.Blocked) result|=2;
            bool wet=submerged;
            if(world.Liquids!=null && !wet)
                for(int dx=-1;dx<=1;dx++) for(int dy=-1;dy<=1;dy++)
                {
                    var near=new CellCoord(cell.X+dx,cell.Y+dy);
                    if(world.Grid.Contains(near) && world.Exploration.Read(near)==CellKnowledge.Visible && world.Liquids.DepthAt(near)>profile.WetDepth) wet=true;
                }
            return wet ? (byte)(result|4) : result;
        }
        private static uint Hash(CellCoord cell)
        { uint value=unchecked((uint)(cell.X*73856093^cell.Y*19349663)); value^=value>>13; return value*1274126177u; }
        private void Draw(Chunk chunk,Sprite sprite,float center,float baseline,Color tint,float lightY,bool hanging)
        {
            if(!chunk.Pages.TryGetValue(sprite.texture,out var page))
            { page=new Page(root.transform,sprite.texture,art); chunk.Pages.Add(sprite.texture,page); }
            var rect=sprite.textureRect; float width=rect.width/profile.PixelsPerCell;
            float height=rect.height/profile.PixelsPerCell*coordinates.CellWidth/coordinates.CellHeight;
            float left=center-width*.5f,right=center+width*.5f,bottom=hanging ? baseline-height : baseline,top=hanging ? baseline : baseline+height;
            var transform=root.transform.worldToLocalMatrix*coordinates.CellToWorld; int start=page.Vertices.Count;
            // The authored alpha silhouette owns the shape; do not stretch its pixels into a triangle.
            page.Vertices.Add(transform.MultiplyPoint3x4(new Vector3(left,bottom,-.04f)));
            page.Vertices.Add(transform.MultiplyPoint3x4(new Vector3(right,bottom,-.04f)));
            page.Vertices.Add(transform.MultiplyPoint3x4(new Vector3(right,top,-.04f)));
            page.Vertices.Add(transform.MultiplyPoint3x4(new Vector3(left,top,-.04f)));
            float u0=rect.xMin/sprite.texture.width,u1=rect.xMax/sprite.texture.width,v0=rect.yMin/sprite.texture.height,v1=rect.yMax/sprite.texture.height;
            page.Uvs.Add(new Vector2(u0,v0));page.Uvs.Add(new Vector2(u1,v0));page.Uvs.Add(new Vector2(u1,v1));page.Uvs.Add(new Vector2(u0,v1));
            var lightWorld=coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(center,lightY,0));
            for(int i=0;i<4;i++) { page.Colors.Add(tint); page.LightPositions.Add(lightWorld); }
            page.Indices.Add(start);page.Indices.Add(start+1);page.Indices.Add(start+2);page.Indices.Add(start);page.Indices.Add(start+2);page.Indices.Add(start+3);
        }
        public void Dispose()
        { foreach(var chunk in chunks) foreach(var page in chunk.Pages.Values) page.Dispose(); UnityEngine.Object.Destroy(root); }
    }
}
