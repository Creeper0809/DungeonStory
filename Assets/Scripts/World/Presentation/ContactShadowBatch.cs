using System;
using System.Runtime.InteropServices;
using Unity.Burst;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    // Ground-plane geometry shared by figures and furniture. No per-object renderer.
    [BurstCompile]
    internal sealed class ContactShadowBatch : IDisposable
    {
        private static readonly Unity.Profiling.ProfilerMarker AddMarker = new("ContactShadow.Add");
        private static readonly Unity.Profiling.ProfilerMarker EndMarker = new("ContactShadow.End");
        private struct Shadow
        {
            internal Matrix4x4 Mapping;
            internal Vector2 Foot, Size;
            internal byte Opacity;
            internal Vector3 Min, Max;
            internal bool Dirty;
        }
        [StructLayout(LayoutKind.Sequential)]
        private struct Vertex { internal Vector3 Position; internal Color32 Color; }
        private static readonly VertexAttributeDescriptor[] Layout = {
            new(VertexAttribute.Position, VertexAttributeFormat.Float32,3),
            new(VertexAttribute.Color, VertexAttributeFormat.UNorm8,4) };
        private static readonly Vector2[] Edge = {
            new(-.5f,-.25f),new(-.375f,-.25f),new(-.375f,-.5f),new(.375f,-.5f),
            new(.375f,-.25f),new(.5f,-.25f),new(.5f,.25f),new(.375f,.25f),
            new(.375f,.5f),new(-.375f,.5f),new(-.375f,.25f),new(-.5f,.25f) };
        private readonly GameObject root;
        private readonly Mesh mesh;
        private readonly MeshRenderer renderer;
        private readonly Material material;
        private readonly Color32 ink;
        private Vertex[] vertices=Array.Empty<Vertex>();
        private Shadow[] shadows=Array.Empty<Shadow>();
        private int[] indices=Array.Empty<int>();
        private int count, submittedCount;
        private bool dirty;
        private Vector3 min,max;
        internal ContactShadowBatch(Transform parent,string name)
        {
            var shader=Resources.Load<Shader>("ContactShadows");
            if(!shader)throw new InvalidOperationException("Missing contact shadow shader.");
            root=new GameObject(name);root.layer=parent.gameObject.layer;root.transform.SetParent(parent,false);
            mesh=new Mesh{name=name,indexFormat=IndexFormat.UInt32};mesh.MarkDynamic();
            root.AddComponent<MeshFilter>().sharedMesh=mesh;
            renderer=root.AddComponent<MeshRenderer>();renderer.shadowCastingMode=ShadowCastingMode.Off;
            // Transparent terrain uses sorting orders 0..8. Depth testing still keeps
            // these ground decals behind opaque figures, furniture and door jambs.
            renderer.sortingOrder=10;
            material=new Material(shader);renderer.sharedMaterial=material;
            Color sourceInk=new Color32(28,24,32,255);
            ink=QualitySettings.activeColorSpace==ColorSpace.Linear?(Color32)sourceInk.linear:(Color32)sourceInk;
        }
        internal void Begin() { count=0;dirty=false;min=Vector3.positiveInfinity;max=Vector3.negativeInfinity; }
        internal void Add(Matrix4x4 mapping,Vector2 foot,Vector2 size,byte opacity)
        {
            using var timing = AddMarker.Auto();
            if(size.x<=0 || size.y<=0 || opacity==0)return;
            if(shadows.Length<=count)Array.Resize(ref shadows,Mathf.NextPowerOfTwo(count+1));
            ref var cached = ref shadows[count];
            // Slot order is part of the mesh. Retain only this slot's derived geometry;
            // moving, reordered and newly visible shadows still update immediately.
            if(cached.Opacity==opacity && cached.Mapping.Equals(mapping) && cached.Foot.Equals(foot) && cached.Size.Equals(size))
            {
                count++;return;
            }
            int start=count*13;
            if(vertices.Length<start+13){Array.Resize(ref vertices,Mathf.NextPowerOfTwo(start+13));dirty=true;}
            cached=new Shadow{Mapping=mapping,Foot=foot,Size=size,Opacity=opacity,Dirty=true};
            dirty=true;
            count++;
        }
        // One Burst call per changed batch, retaining the exact original vertex math.
        // Moving figures submit inputs only; managed Add no longer transforms 13 vertices.
        [BurstCompile(FloatMode = FloatMode.Strict)]
        private static unsafe void Build(Shadow* shadows, Vertex* vertices, Vector2* edge, int count,
            in Color32 ink, out Vector3 min, out Vector3 max)
        {
            min=Vector3.positiveInfinity;max=Vector3.negativeInfinity;
            for(int n=0;n<count;n++)
            {
                ref var shadow=ref shadows[n];
                if(shadow.Dirty)
                {
                    var low=Vector3.positiveInfinity;var high=Vector3.negativeInfinity;
                    var color=ink;color.a=shadow.Opacity;
                    for(int i=0;i<13;i++)
                    {
                        var offset=i==0?Vector2.zero:Vector2.Scale(edge[i-1],shadow.Size);
                        var point=shadow.Mapping.MultiplyPoint3x4(new Vector3(shadow.Foot.x+offset.x,shadow.Foot.y+offset.y,.09f));
                        vertices[n*13+i]=new Vertex{Position=point,Color=color};
                        low=Vector3.Min(low,point);high=Vector3.Max(high,point);
                    }
                    shadow.Min=low;shadow.Max=high;shadow.Dirty=false;
                }
                min=Vector3.Min(min,shadow.Min);max=Vector3.Max(max,shadow.Max);
            }
        }
        internal unsafe void End()
        {
            using var timing = EndMarker.Auto();
            renderer.enabled=count>0;
            if(count==0){submittedCount=0;return;}
            if(!dirty&&submittedCount==count)return;
            fixed(Shadow* input=shadows)
            fixed(Vertex* output=vertices)
            fixed(Vector2* edge=Edge)
                Build(input,output,edge,count,in ink,out min,out max);
            int vertexCount=count*13,indexCount=count*36;
            bool topology=submittedCount!=count||mesh.vertexCount<vertexCount;
            if(mesh.vertexCount<vertexCount)mesh.SetVertexBufferParams(Mathf.NextPowerOfTwo(vertexCount),Layout);
            mesh.SetVertexBufferData(vertices,0,0,vertexCount,0,MeshUpdateFlags.DontRecalculateBounds);
            var bounds=new Bounds((min+max)*.5f,max-min);
            if(topology)
            {
                if(indices.Length<indexCount)Array.Resize(ref indices,Mathf.NextPowerOfTwo(indexCount));
                for(int n=0;n<count;n++)for(int i=0;i<12;i++)
                {int j=n*36+i*3;indices[j]=n*13;indices[j+1]=n*13+i+1;indices[j+2]=n*13+(i+1)%12+1;}
                mesh.SetIndexBufferParams(indices.Length,IndexFormat.UInt32);
                mesh.SetIndexBufferData(indices,0,0,indexCount,MeshUpdateFlags.DontRecalculateBounds);
            }
            mesh.SetSubMesh(0,new SubMeshDescriptor(0,indexCount){vertexCount=vertexCount,bounds=bounds},MeshUpdateFlags.DontRecalculateBounds);
            mesh.bounds=bounds;submittedCount=count;
        }
        public void Dispose(){UnityEngine.Object.Destroy(root);UnityEngine.Object.Destroy(mesh);UnityEngine.Object.Destroy(material);}
    }
}
