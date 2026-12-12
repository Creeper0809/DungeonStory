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
    // Opaque base masks live terrain; the following art pages contain observed static values only.
    internal sealed class LocalExplorationView : IDisposable
    {
        private const int ChunkSize=16;
        private readonly GridWorld world;
        private readonly GridCoordinates coordinates;
        private readonly WorldSiteArtSO art;
        private readonly GameObject root;
        private readonly Chunk[] chunks;
        private readonly int columns;
        private readonly LocalExplorationMask mask;
        private readonly LocalExcavationPlanView plans;
        private long revision=-1, topologyRevision=-1;
        private sealed class Page : IDisposable
        {
            internal readonly GameObject Root;
            internal readonly Mesh Mesh;
            internal readonly Material Material;
            internal readonly List<Vector3> Vertices=new();
            internal readonly List<Vector2> Uvs=new();
            internal readonly List<Color32> Colors=new();
            internal readonly List<int> Indices=new();
            internal Page(Transform parent,Texture texture,int layer)
            {
                Root=new GameObject(layer==0 ? "Opaque knowledge mask" : "Remembered terrain art");
                Root.layer=parent.gameObject.layer; Root.transform.SetParent(parent,false);
                Mesh=new Mesh { name="Local knowledge chunk" }; Mesh.MarkDynamic();
                Root.AddComponent<MeshFilter>().sharedMesh=Mesh;
                Material=new Material(Resources.Load<Shader>("LocalExploration")) { mainTexture=texture };
                Material.renderQueue=4900+layer;
                Material.SetFloat("_RememberedArt",layer==3 ? 1 : 0);
                var renderer=Root.AddComponent<MeshRenderer>(); renderer.sharedMaterial=Material;
                renderer.sortingOrder=32750+layer;
                renderer.shadowCastingMode=ShadowCastingMode.Off; renderer.receiveShadows=false;
            }
            internal void Clear() { Vertices.Clear(); Uvs.Clear(); Colors.Clear(); Indices.Clear(); }
            internal void Upload() { Mesh.Clear(); Mesh.SetVertices(Vertices); Mesh.SetUVs(0,Uvs); Mesh.SetColors(Colors); Mesh.SetTriangles(Indices,0); Mesh.RecalculateBounds(); }
            public void Dispose() { UnityEngine.Object.Destroy(Root); UnityEngine.Object.Destroy(Mesh); UnityEngine.Object.Destroy(Material); }
        }
        private sealed class Chunk
        {
            internal readonly Dictionary<(Texture Texture,int Layer),Page> Pages=new();
            internal readonly CellKnowledge[] States=new CellKnowledge[ChunkSize*ChunkSize];
            internal readonly CellData[] Data=new CellData[ChunkSize*ChunkSize];
            internal readonly BoundaryKind[] Edges=new BoundaryKind[ChunkSize*ChunkSize*4];
            internal bool Initialized;
            internal long Revision=-1;
        }
        internal LocalExplorationView(Transform parent,GridWorld world,GridCoordinates coordinates,WorldSiteArtSO palette,GridWorldBehaviour host,Action<CommandBuffer,Camera> bindTerrain)
        {
            this.world=world; this.coordinates=coordinates; art=WorldSiteArtSO.Resolve(palette);
            if(world.Exploration!=null && host!=null) mask=new LocalExplorationMask(host,world,coordinates,art,bindTerrain);
            root=new GameObject("Local exploration memory") { layer=parent.gameObject.layer };
            root.transform.SetParent(parent,false);
            plans=new LocalExcavationPlanView(root.transform,world.Construction.Ground,coordinates);
            columns=(world.Grid.Width+ChunkSize-1)/ChunkSize;
            chunks=new Chunk[columns*((world.Grid.Height+ChunkSize-1)/ChunkSize)];
            for(int i=0;i<chunks.Length;i++) chunks[i]=new Chunk();
            Refresh();
        }
        internal void Refresh()
        {
            plans.Refresh();
            var knowledge=world.Exploration;
            if(knowledge==null) { root.SetActive(false); return; }
            root.SetActive(true);
            bool topologyChanged=topologyRevision!=world.Grid.Revision;
            if(revision==knowledge.Revision && !topologyChanged) return;
            topologyRevision=world.Grid.Revision;
            revision=knowledge.Revision;
            for(int index=0;index<chunks.Length;index++)
            {
                var chunk=chunks[index]; int x0=index%columns*ChunkSize,y0=index/columns*ChunkSize;
                long changedAt=knowledge.ReadChunkRevision(index%columns,index/columns);
                if(chunk.Initialized && chunk.Revision==changedAt && !topologyChanged) continue;
                chunk.Revision=changedAt;
                mask?.UpdateChunk(x0,y0);
                for(int row=0;row<ChunkSize && y0+row<world.Grid.Height;row++)
                for(int col=0;col<ChunkSize && x0+col<world.Grid.Width;col++)
                {
                    int slot=row*ChunkSize+col; var cell=new CellCoord(x0+col,y0+row);
                    var state=knowledge.Read(cell);
                    knowledge.TryReadRemembered(cell,out var memory);
                    chunk.States[slot]=state; chunk.Data[slot]=memory.Data;
                    for(int side=0;side<4;side++)
                    {
                        var edge=Boundary(cell,side);
                        var kind=knowledge.TryReadRememberedBoundary(edge,out var remembered) ? remembered.Boundary.Kind : BoundaryKind.Open;
                        chunk.Edges[slot*4+side]=kind;
                    }
                }
                chunk.Initialized=true;
                foreach(var page in chunk.Pages.Values) page.Clear();
                for(int row=0;row<ChunkSize && y0+row<world.Grid.Height;row++)
                for(int col=0;col<ChunkSize && x0+col<world.Grid.Width;col++)
                {
                    int slot=row*ChunkSize+col,x=x0+col,y=y0+row;
                    var cell=new CellCoord(x,y);
                    // A global horizon cuts holes below raised ground. Only actual exterior air
                    // can expose the distant backdrop; hidden solid and cave cells stay opaque.
                    bool sky=chunk.States[slot]==CellKnowledge.Unknown ?
                        world.Grid.TryGetCell(cell,out var data) && data.Area==CellArea.Exterior :
                        chunk.Data[slot].Area==CellArea.Exterior;
                    if(!sky) Quad(chunk,null,x,y,x+1,y+1,new Color32(0,0,0,255));

                }
                foreach(var page in chunk.Pages.Values) page.Upload();
            }
        }
        private static BoundaryCoord Boundary(CellCoord cell,int side) => side<2 ?
            new BoundaryCoord(cell.X,cell.Y+side,BoundaryAxis.Horizontal) : new BoundaryCoord(cell.X+side-2,cell.Y,BoundaryAxis.Vertical);
        private void Quad(Chunk chunk,Sprite sprite,float x0,float y0,float x1,float y1,Color32 color,Rect? clip=null,int layer=-1)
        {
            float originalX0=x0,originalY0=y0,originalX1=x1,originalY1=y1;
            if(clip.HasValue)
            {
                var bounds=clip.Value;
                x0=Mathf.Max(x0,bounds.xMin); y0=Mathf.Max(y0,bounds.yMin);
                x1=Mathf.Min(x1,bounds.xMax); y1=Mathf.Min(y1,bounds.yMax);
                if(x0>=x1 || y0>=y1) return;
            }
            Texture texture=sprite ? sprite.texture : Texture2D.whiteTexture;
            if(layer<0) layer=sprite ? 1 : 0;
            var pageKey=(texture,layer);
            if(!chunk.Pages.TryGetValue(pageKey,out var page))
            {
                page=new Page(root.transform,texture,layer);
                chunk.Pages.Add(pageKey,page);
            }
            int start=page.Vertices.Count; var mapping=root.transform.worldToLocalMatrix*coordinates.CellToWorld;
            page.Vertices.Add(mapping.MultiplyPoint3x4(new Vector3(x0,y0,0))); page.Vertices.Add(mapping.MultiplyPoint3x4(new Vector3(x1,y0,0)));
            page.Vertices.Add(mapping.MultiplyPoint3x4(new Vector3(x1,y1,0))); page.Vertices.Add(mapping.MultiplyPoint3x4(new Vector3(x0,y1,0)));
            var rect=sprite ? sprite.textureRect : new Rect(0,0,1,1);
            float u0=rect.xMin/texture.width,u1=rect.xMax/texture.width,v0=rect.yMin/texture.height,v1=rect.yMax/texture.height;
            if(clip.HasValue)
            {
                float du=u1-u0,dv=v1-v0;
                u1=u0+du*(x1-originalX0)/(originalX1-originalX0); u0+=du*(x0-originalX0)/(originalX1-originalX0);
                v1=v0+dv*(y1-originalY0)/(originalY1-originalY0); v0+=dv*(y0-originalY0)/(originalY1-originalY0);
            }
            page.Uvs.Add(new Vector2(u0,v0)); page.Uvs.Add(new Vector2(u1,v0)); page.Uvs.Add(new Vector2(u1,v1)); page.Uvs.Add(new Vector2(u0,v1));
            for(int i=0;i<4;i++) page.Colors.Add(color);
            page.Indices.Add(start); page.Indices.Add(start+1); page.Indices.Add(start+2); page.Indices.Add(start); page.Indices.Add(start+2); page.Indices.Add(start+3);
        }
        public void Dispose() { plans.Dispose(); mask?.Dispose(); foreach(var chunk in chunks) foreach(var page in chunk.Pages.Values) page.Dispose(); UnityEngine.Object.Destroy(root); }
    }
}
