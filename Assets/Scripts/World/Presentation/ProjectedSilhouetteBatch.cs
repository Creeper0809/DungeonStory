using System;
using System.Collections.Generic;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Only sprite/pose geometry is cached. Light direction and visibility are evaluated at draw time.
    internal sealed class ProjectedSilhouetteBatch : IDisposable
    {
        private sealed class Shape
        {
            internal Vector2[] Points,Uv;
            internal ushort[] Indices;
        }
        private readonly ItemSpriteBatch batch;
        private readonly Dictionary<Sprite,Shape> shapes=new();
        internal ProjectedSilhouetteBatch(Transform parent,string name)
            =>batch=new ItemSpriteBatch(parent,name,"ProjectedSilhouette",9);
        internal void Begin(Matrix4x4 cellToLocal){batch.Begin();batch.SetEffectMapping(cellToLocal);}
        internal void AddTriangle(Texture texture,Vector3 a,Vector3 b,Vector3 c,Vector2 ua,Vector2 ub,Vector2 uc,Vector2 foot,byte opacity=255,
            Vector4? maskA=null,Vector4? maskB=null,Vector4? maskC=null)
            =>batch.AddProjectedTriangle(texture,a,b,c,ua,ub,uc,foot,new Color32(255,255,255,opacity),maskA,maskB,maskC);
        internal void AddSprite(Sprite sprite,Vector2 pivot,Vector2 scale,Vector2 foot,byte opacity=255)
            =>AddSprite(sprite,Matrix4x4.TRS(pivot,Quaternion.identity,new Vector3(scale.x,scale.y,1)),foot,opacity);
        internal void AddSprite(Sprite sprite,Matrix4x4 spriteToCell,Vector2 foot,byte opacity=255)
        {
            if(!sprite || opacity==0)return;
            if(!shapes.TryGetValue(sprite,out var shape))
                shapes.Add(sprite,shape=new Shape{Points=sprite.vertices,Uv=sprite.uv,Indices=sprite.triangles});
            for(int i=0;i<shape.Indices.Length;i+=3)
            {
                int a=shape.Indices[i],b=shape.Indices[i+1],c=shape.Indices[i+2];
                Vector3 Point(int index)=>spriteToCell.MultiplyPoint3x4(shape.Points[index]);
                AddTriangle(sprite.texture,Point(a),Point(b),Point(c),shape.Uv[a],shape.Uv[b],shape.Uv[c],foot,opacity);
            }
        }
        internal void End()=>batch.End();
        public void Dispose(){batch.Dispose();shapes.Clear();}
    }
}
