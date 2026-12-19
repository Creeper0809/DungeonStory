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
            internal Vector4 Mask;
        }
        private static readonly VertexAttributeDescriptor[] Layout = {
            new(VertexAttribute.Position, VertexAttributeFormat.Float32, 3),
            new(VertexAttribute.Color, VertexAttributeFormat.UNorm8, 4),
            new(VertexAttribute.TexCoord0, VertexAttributeFormat.Float32, 2),
            new(VertexAttribute.TexCoord1, VertexAttributeFormat.Float32, 4),
            new(VertexAttribute.TexCoord2, VertexAttributeFormat.Float32, 4)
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
            internal Page(ItemSpriteBatch batch,Texture texture)
            {
                Root=new GameObject(batch.name);Root.layer=batch.parent.gameObject.layer;Root.transform.SetParent(batch.parent,false);
                Mesh=new Mesh{name="Carried item quads",indexFormat=IndexFormat.UInt32};Mesh.MarkDynamic();
                Root.AddComponent<MeshFilter>().sharedMesh=Mesh;
                Renderer=Root.AddComponent<MeshRenderer>();Renderer.shadowCastingMode=ShadowCastingMode.Off;Renderer.receiveShadows=false;
                var shader = batch.effectShader ?? (batch.additive ? "FlameGlow" : "LayeredCharacter");
                Material=new Material(Resources.Load<Shader>(shader)){mainTexture=texture,name=batch.effectShader ?? "Carried pixel art"};
                if (batch.effectShader == null && !batch.additive)
                {
                    Material.SetFloat("_SurfaceLighting",batch.emissive?0:1);
                    if(batch.emissive)Material.SetFloat("_UnlitArtwork",1);
                    Material.SetFloat("_ItemGeometry",1);
                    if(batch.silhouette){Material.SetFloat("_Silhouette",1);Material.renderQueue--;}
                }
                Renderer.sortingOrder = batch.sortingOrder;
                Renderer.sharedMaterial=Material;
                if(batch.effectMapping.HasValue) Material.SetMatrix("_ShadowCellToLocal",batch.effectMapping.Value);
            }
            public void Dispose(){Release(Root);Release(Mesh);Release(Material);}
            private static void Release(UnityEngine.Object target)
            { if(Application.isPlaying)UnityEngine.Object.Destroy(target);else UnityEngine.Object.DestroyImmediate(target); }
        }
        private readonly Transform parent;
        private readonly string name, effectShader;
        private readonly int sortingOrder;
        private readonly bool silhouette;
        private readonly bool emissive,additive;
        private readonly Dictionary<Texture,Page> pages=new();
        private bool visible = true;
        private Matrix4x4? effectMapping;
        internal void SetEffectMapping(Matrix4x4 mapping)
        {
            if(effectMapping.HasValue && effectMapping.Value==mapping)return;
            effectMapping=mapping;
            foreach(var page in pages.Values){page.Material.SetMatrix("_ShadowCellToLocal",mapping);page.Dirty=true;}
        }
        // Triangle inputs retain real atlas UVs, including tightly packed sprite geometry.
        internal void AddProjectedTriangle(Texture texture,Vector3 a,Vector3 b,Vector3 c,Vector2 ua,Vector2 ub,Vector2 uc,
            Vector2 foot,Color32 opacity,Vector4? maskA=null,Vector4? maskB=null,Vector4? maskC=null)
        {
            var page=PageFor(texture);var anchor=new Vector4(foot.x,foot.y,0,0);
            WriteVertex(page,a,ua,opacity,anchor,maskA??Vector4.one);WriteVertex(page,b,ub,opacity,anchor,maskB??Vector4.one);
            WriteVertex(page,c,uc,opacity,anchor,maskC??Vector4.one);WriteVertex(page,c,uc,opacity,anchor,maskC??Vector4.one);
        }
        internal ItemSpriteBatch(Transform parent,string name="Carried item atlas",bool silhouette=false,bool emissive=false,bool additive=false)
        {
            this.parent=parent; this.name=name; this.silhouette=silhouette; this.emissive=emissive; this.additive=additive;
        }
        internal ItemSpriteBatch(Transform parent, string name, string effectShader, int sortingOrder = 0) : this(parent, name)
        {
            this.effectShader = effectShader;
            this.sortingOrder = sortingOrder;
        }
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
            var page=PageFor(texture);
            Write(center-right-up);Write(center+right-up);Write(center+right+up);Write(center-right+up);
            void Write(Vector2 point) => WriteVertex(page,mapping.MultiplyPoint3x4(new Vector3(point.x,point.y,depth)),Vector2.one*.5f,tint,ClipAt(point.y,visibleWindows));
        }
        // Effect quads carry the distance to each edge in source pixels, independent of camera zoom.
        internal void AddPixelRect(Vector2 origin, Vector2 size, float pixelSize, float depth, Matrix4x4 mapping)
        {
            var page = PageFor(Texture2D.whiteTexture);
            Write(0, 0); Write(size.x, 0); Write(size.x, size.y); Write(0, size.y);
            void Write(float x, float y)
            {
                var point = new Vector3(origin.x + x * pixelSize, origin.y + y * pixelSize, depth);
                WriteVertex(page, mapping.MultiplyPoint3x4(point), Vector2.zero, Color.white,
                    new Vector4(x, y, size.x - x, size.y - y));
            }
        }
        private Page PageFor(Texture texture)
        {
            if (!pages.TryGetValue(texture, out var page)) pages.Add(texture, page = new Page(this, texture));
            return page;
        }

        // The effect pass has room to fade outside the sprite. TEXCOORD1 carries
        // sprite-relative position (edges at +/-1) and the cell that owns the effect.
        internal void AddPaddedEffect(Sprite sprite, Vector2 center, float pixelSize, float depth, Matrix4x4 mapping, Vector2 owner)
        {
            var texture = sprite.texture;
            var page = PageFor(texture);
            var rect = sprite.rect;
            Write(-2,-2); Write(2,-2); Write(2,2); Write(-2,2);
            void Write(float x, float y)
            {
                var offset = new Vector2(x * rect.width, y * rect.height) * .5f;
                var point = center + offset * pixelSize;
                var texel = rect.center + offset;
                var uv = new Vector2(texel.x / texture.width, texel.y / texture.height);
                WriteVertex(page, mapping.MultiplyPoint3x4(new Vector3(point.x, point.y, depth)),
                    uv, Color.white, new Vector4(x, y, owner.x, owner.y));
            }
        }
        private static void WriteVertex(Page p,Vector3 position,Vector2 uv,Color32 tint,Vector4 clip,Vector4 mask=default)
        {
            var vertex = new Vertex { Position=position, Uv=uv, Color=tint, Clip=clip, Mask=mask };
            if(p.Count==p.Vertices.Count){p.Vertices.Add(vertex);p.Dirty=true;}
            else
            {
                var old = p.Vertices[p.Count];
                p.Dirty|=old.Position!=position || old.Uv!=uv || !old.Color.Equals(tint) || old.Clip!=clip || old.Mask!=mask;
                p.Vertices[p.Count]=vertex;
            }
            p.Count++;
        }
        private void Append(Sprite sprite,Rect rect,Rect region,Vector2 center,float pixelSize,float depth,Color32 tint,Matrix4x4 mapping,Vector4? visibleWindows=null)
        {
            float left=Mathf.Clamp(Mathf.Floor(region.xMin),0,rect.width),right=Mathf.Clamp(Mathf.Floor(region.xMax),0,rect.width);
            float bottom=Mathf.Clamp(Mathf.Floor(region.yMin),0,rect.height),top=Mathf.Clamp(Mathf.Floor(region.yMax),0,rect.height);
            if(right<=left || top<=bottom)return;
            var p=PageFor(sprite.texture);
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
                if(effectShader=="ProjectedSilhouette" && effectMapping.HasValue)
                {
                    var projectedBounds=new Bounds(effectMapping.Value.MultiplyPoint3x4(p.Vertices[0].Position),Vector3.zero);
                    for(int i=1;i<p.Count;i++)projectedBounds.Encapsulate(effectMapping.Value.MultiplyPoint3x4(p.Vertices[i].Position));
                    projectedBounds.Expand(effectMapping.Value.MultiplyVector(Vector3.one*10).magnitude);
                    bounds=projectedBounds;
                }
                p.Mesh.subMeshCount=1;
                p.Mesh.SetSubMesh(0,new SubMeshDescriptor(0,p.Count/4*6){vertexCount=p.Count,bounds=bounds},UploadFlags);
                p.Mesh.bounds=bounds;p.Submitted=p.Count;p.Dirty=false;
            }
        }
        public void Dispose(){foreach(var p in pages.Values)p.Dispose();pages.Clear();}
    }
}
