using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    // Shared atlas quads for carried, stored and in-progress item representations. No inventory state.
    internal sealed class ItemSpriteBatch : IDisposable
    {
        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        private struct Vertex
        {
            internal Vector3 Position;
            internal Color32 Color;
            internal Vector2 Uv;
            internal Vector4 Clip;
        }
        private static readonly VertexAttributeDescriptor[] Layout = {
            new(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
            new(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4)
        };
        private const MeshUpdateFlags UploadFlags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;
        private sealed class Page : IDisposable
        {
            internal readonly GameObject Root;
            internal readonly Mesh Mesh;
            internal readonly MeshRenderer Renderer;
            internal readonly Material Material;
            internal readonly List<Vertex> Vertices=new();
            internal readonly List<int> Indices=new();
            internal int Count, Submitted;
            internal int VertexCapacity;
            internal bool Dirty;
            internal Page(Transform parent,Texture texture,string name,bool silhouette,bool emissive,bool additive)
            {
                Root=new GameObject(name);Root.layer=parent.gameObject.layer;Root.transform.SetParent(parent,false);
                Mesh=new Mesh{name="Carried item quads",indexFormat=IndexFormat.UInt32};Mesh.MarkDynamic();
                Root.AddComponent<MeshFilter>().sharedMesh=Mesh;
                Renderer=Root.AddComponent<MeshRenderer>();Renderer.shadowCastingMode=ShadowCastingMode.Off;Renderer.receiveShadows=false;
                Material=new Material(Resources.Load<Shader>(additive?"FlameGlow":"LayeredCharacter")){mainTexture=texture,name="Carried pixel art"};
                if(!additive)Material.SetFloat("_SurfaceLighting",emissive?0:1);
                if(emissive)Material.SetFloat("_UnlitArtwork",1);
                if(!additive)Material.SetFloat("_ItemGeometry",1);
                if(silhouette){Material.SetFloat("_Silhouette",1);Material.renderQueue--;}
                Renderer.sharedMaterial=Material;
            }
            public void Dispose(){Release(Root);Release(Mesh);Release(Material);}
            private static void Release(UnityEngine.Object target)
            { if(Application.isPlaying)UnityEngine.Object.Destroy(target);else UnityEngine.Object.DestroyImmediate(target); }
        }
        private readonly Transform parent;
        private readonly string name;
        private readonly bool silhouette;
        private readonly bool emissive,additive;
        private readonly Dictionary<Texture,Page> pages=new();
        private bool visible = true;
        internal ItemSpriteBatch(Transform parent,string name="Carried item atlas",bool silhouette=false,bool emissive=false,bool additive=false){this.parent=parent;this.name=name;this.silhouette=silhouette;this.emissive=emissive;this.additive=additive;}
        internal void SetVisible(bool show)
        { visible=show; foreach(var page in pages.Values)page.Root.SetActive(show); }
        internal void Begin(){foreach(var page in pages.Values){page.Count=0;page.Dirty=false;}}
        internal void Add(Sprite sprite,Vector2 center,float pixelSize,float depth,Color32 tint,Matrix4x4 mapping,Vector4? visibleWindows=null)
        {
            var rect=sprite.rect;
            Append(sprite,rect,new Rect(0,0,rect.width,rect.height),center,pixelSize,depth,tint,mapping,visibleWindows);
        }
        // Crop source pixels without changing their world size or the sprite's original anchor.
        internal void AddRegion(Sprite sprite,Rect region,Vector2 center,float pixelSize,float depth,Color32 tint,Matrix4x4 mapping)
            =>Append(sprite,sprite.rect,region,center,pixelSize,depth,tint,mapping);
        internal void AddQuad(Vector2 center,Vector2 right,Vector2 up,float depth,Color32 tint,Matrix4x4 mapping,Vector4? visibleWindows=null)
        {
            var texture=Texture2D.whiteTexture;
            if(!pages.TryGetValue(texture,out var page))pages.Add(texture,page=new Page(parent,texture,name,silhouette,emissive,additive));
            Write(center-right-up);Write(center+right-up);Write(center+right+up);Write(center-right+up);
            void Write(Vector2 point) => WriteVertex(page,mapping.MultiplyPoint3x4(new Vector3(point.x,point.y,depth)),Vector2.one*.5f,tint,ClipAt(point.y,visibleWindows));
        }
        private static void WriteVertex(Page p,Vector3 position,Vector2 uv,Color32 tint,Vector4 clip)
        {
            var vertex = new Vertex { Position=position, Uv=uv, Color=tint, Clip=clip };
            if(p.Count==p.Vertices.Count){p.Vertices.Add(vertex);p.Dirty=true;}
            else
            {
                var old = p.Vertices[p.Count];
                p.Dirty|=old.Position!=position || old.Uv!=uv || !old.Color.Equals(tint) || old.Clip!=clip;
                p.Vertices[p.Count]=vertex;
            }
            p.Count++;
        }
        private void Append(Sprite sprite,Rect rect,Rect region,Vector2 center,float pixelSize,float depth,Color32 tint,Matrix4x4 mapping,Vector4? visibleWindows=null)
        {
            float left=Mathf.Clamp(Mathf.Floor(region.xMin),0,rect.width),right=Mathf.Clamp(Mathf.Floor(region.xMax),0,rect.width);
            float bottom=Mathf.Clamp(Mathf.Floor(region.yMin),0,rect.height),top=Mathf.Clamp(Mathf.Floor(region.yMax),0,rect.height);
            if(right<=left || top<=bottom)return;
            if(!pages.TryGetValue(sprite.texture,out var p))pages.Add(sprite.texture,p=new Page(parent,sprite.texture,name,silhouette,emissive,additive));
            var pivot=sprite.pivot;
            Write(left,bottom);Write(right,bottom);Write(right,top);Write(left,top);
            void Write(float x,float y)
            {
                var position=mapping.MultiplyPoint3x4(new Vector3(center.x+(x-pivot.x)*pixelSize,center.y+(y-pivot.y)*pixelSize,depth));
                var uv=new Vector2((rect.x+x)/sprite.texture.width,(rect.y+y)/sprite.texture.height);
                WriteVertex(p,position,uv,tint,ClipAt(center.y+(y-pivot.y)*pixelSize,visibleWindows));
            }
        }
        private static Vector4 ClipAt(float y,Vector4? visibleWindows) => visibleWindows is Vector4 w
            ? new Vector4(y-w.x,w.w-y,w.y-y,y-w.z) : Vector4.one;
        internal void End()
        {
            foreach(var p in pages.Values)
            {
                p.Root.SetActive(visible);
                p.Renderer.enabled=p.Count>0;
                if(p.Count==0){p.Submitted=0;continue;}
                if(!p.Dirty&&p.Submitted==p.Count)continue;
                // Cargo counts shrink and grow during handoffs. Retain the native
                // buffers and change the drawn range instead of recreating resources.
                if(p.VertexCapacity<p.Count)
                {
                    p.VertexCapacity=Mathf.NextPowerOfTwo(p.Count);
                    p.Mesh.SetVertexBufferParams(p.VertexCapacity,Layout);
                    p.Indices.Clear();
                    for(int i=0;i<p.VertexCapacity;i+=4){p.Indices.Add(i);p.Indices.Add(i+1);p.Indices.Add(i+2);p.Indices.Add(i);p.Indices.Add(i+2);p.Indices.Add(i+3);}
                    p.Mesh.SetIndexBufferParams(p.Indices.Count,IndexFormat.UInt32);
                    p.Mesh.SetIndexBufferData(p.Indices,0,0,p.Indices.Count,UploadFlags);
                }
                p.Mesh.SetVertexBufferData(p.Vertices,0,0,p.Count,0,UploadFlags);
                var bounds=new Bounds(p.Vertices[0].Position,Vector3.zero);
                for(int i=1;i<p.Count;i++)bounds.Encapsulate(p.Vertices[i].Position);
                p.Mesh.subMeshCount=1;
                p.Mesh.SetSubMesh(0,new SubMeshDescriptor(0,p.Count/4*6){vertexCount=p.Count,bounds=bounds},UploadFlags);
                p.Mesh.bounds=bounds;p.Submitted=p.Count;p.Dirty=false;
            }
        }
        public void Dispose(){foreach(var p in pages.Values)p.Dispose();pages.Clear();}
    }
}
