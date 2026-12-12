using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    // Player-authored coordinates are visible above fog. No resource or terrain query is used.
    internal sealed class LocalExcavationPlanView : IDisposable
    {
        private readonly GroundResourceField ground;
        private readonly GridCoordinates coordinates;
        private readonly GameObject root;
        private readonly Mesh mesh;
        private readonly Material material;
        private readonly List<CellCoord> shown=new();
        private readonly List<Vector3> vertices=new();
        private readonly List<Color32> colors=new();
        private readonly List<Vector2> uvs=new();
        private readonly List<int> triangles=new();
        private long revision=-1;
        internal LocalExcavationPlanView(Transform parent,GroundResourceField ground,GridCoordinates coordinates)
        {
            this.ground=ground;this.coordinates=coordinates;
            root=new GameObject("Pending excavation outlines") {layer=parent.gameObject.layer};root.transform.SetParent(parent,false);
            mesh=new Mesh {name="Player excavation plan cells",indexFormat=IndexFormat.UInt32};mesh.MarkDynamic();
            root.AddComponent<MeshFilter>().sharedMesh=mesh;
            material=new Material(Resources.Load<Shader>("LocalExploration")) {mainTexture=Texture2D.whiteTexture,renderQueue=4904};
            material.SetFloat("_RememberedArt",0);
            var renderer=root.AddComponent<MeshRenderer>();renderer.sharedMaterial=material;renderer.sortingOrder=32754;
            renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;
            Refresh();
        }
        internal void Refresh()
        {
            if(revision==ground.Revision)return;
            revision=ground.Revision;
            var plans=ground.PendingExcavationPlans;
            bool same=plans.Count==shown.Count;
            for(int i=0;same && i<plans.Count;i++)same=plans[i]==shown[i];
            if(same)return;
            shown.Clear();vertices.Clear();colors.Clear();uvs.Clear();triangles.Clear();
            var mapping=root.transform.worldToLocalMatrix*coordinates.CellToWorld;
            for(int i=0;i<plans.Count;i++)
            {
                var cell=plans[i];shown.Add(cell);
                const float inset=.075f,width=.025f;
                float left=cell.X+inset,right=cell.X+1-inset,bottom=cell.Y+inset,top=cell.Y+1-inset;
                Quad(left,bottom,right,bottom+width);Quad(left,top-width,right,top);
                Quad(left,bottom+width,left+width,top-width);Quad(right-width,bottom+width,right,top-width);
            }
            mesh.Clear();mesh.SetVertices(vertices);mesh.SetColors(colors);mesh.SetUVs(0,uvs);mesh.SetTriangles(triangles,0);mesh.RecalculateBounds();
            void Quad(float x0,float y0,float x1,float y1)
            {
                int start=vertices.Count;
                vertices.Add(mapping.MultiplyPoint3x4(new Vector3(x0,y0,0)));vertices.Add(mapping.MultiplyPoint3x4(new Vector3(x1,y0,0)));
                vertices.Add(mapping.MultiplyPoint3x4(new Vector3(x1,y1,0)));vertices.Add(mapping.MultiplyPoint3x4(new Vector3(x0,y1,0)));
                for(int j=0;j<4;j++) {colors.Add(new Color32(224,193,91,220));uvs.Add(Vector2.zero);}
                triangles.Add(start);triangles.Add(start+1);triangles.Add(start+2);triangles.Add(start);triangles.Add(start+2);triangles.Add(start+3);
            }
        }
        public void Dispose() {UnityEngine.Object.Destroy(root);UnityEngine.Object.Destroy(mesh);UnityEngine.Object.Destroy(material);}
    }
}
