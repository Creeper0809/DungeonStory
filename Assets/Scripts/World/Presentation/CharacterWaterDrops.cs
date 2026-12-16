using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    // One bounded visual pool per character batch. Drops never produce game water.
    internal sealed class CharacterWaterDrops : IDisposable
    {
        private struct Drop
        {
            internal Vector3 Origin, Right, Up;
            internal Color32 Color;
            internal double Born;
            internal float FloorPixels;
            internal float VxPixels, VyPixels;
            internal byte Kind; // 0 = drip, 1 = splash, 2 = warm steam wisp
            internal bool Active;
        }
        private readonly Drop[] drops = new Drop[512];
        private readonly List<Vector3> vertices = new(4096);
        private readonly List<Color32> colors = new(4096);
        private readonly List<int> indices = new(6144);
        private readonly GameObject root;
        private readonly Mesh mesh;
        private readonly MeshRenderer renderer;
        private readonly Material material;
        private int cursor, activeCount;
        internal CharacterWaterDrops(Transform parent)
        {
            var shader=Resources.Load<Shader>("CharacterWaterDrops");
            if(!shader)throw new InvalidOperationException("Missing character water drop shader.");
            root=new GameObject("Character water drops"){layer=parent.gameObject.layer};root.transform.SetParent(parent,false);
            mesh=new Mesh{name=root.name,indexFormat=IndexFormat.UInt32};mesh.MarkDynamic();
            root.AddComponent<MeshFilter>().sharedMesh=mesh;
            renderer=root.AddComponent<MeshRenderer>();renderer.shadowCastingMode=ShadowCastingMode.Off;
            renderer.sortingOrder=35;material=new Material(shader);renderer.sharedMaterial=material;
        }
        internal void Clear()
        { Array.Clear(drops,0,drops.Length);activeCount=0;mesh.Clear();renderer.enabled=false; }
        internal void Emit(Vector3 origin,Vector3 right,Vector3 up,float floorPixels,Color color,double now)
        {
            if(floorPixels<2)return;
            if(!drops[cursor].Active)activeCount++;
            drops[cursor]=new Drop{Origin=origin,Right=right,Up=up,FloorPixels=floorPixels,VxPixels=0,VyPixels=0,Born=now,Active=true,
                Color=(Color32)(QualitySettings.activeColorSpace==ColorSpace.Linear?color.linear:color)};
            cursor=(cursor+1)%drops.Length;
        }
        internal void EmitSplash(Vector3 origin,Vector3 right,Vector3 up,float vxPixels,float vyPixels,float floorPixels,Color color,double now)
        {
            if(floorPixels<2)return;
            if(!drops[cursor].Active)activeCount++;
            drops[cursor]=new Drop{Origin=origin,Right=right,Up=up,FloorPixels=floorPixels,VxPixels=vxPixels,VyPixels=vyPixels,Kind=1,Born=now,Active=true,
                Color=(Color32)(QualitySettings.activeColorSpace==ColorSpace.Linear?color.linear:color)};
            cursor=(cursor+1)%drops.Length;
        }
        internal void EmitSteam(Vector3 origin,Vector3 right,Vector3 up,float risePixels,float driftSeed,Color color,double now)
        {
            if(risePixels<4)return;
            if(!drops[cursor].Active)activeCount++;
            drops[cursor]=new Drop{Origin=origin,Right=right,Up=up,FloorPixels=risePixels,VxPixels=driftSeed,VyPixels=1.65f,Kind=2,Born=now,Active=true,
                Color=(Color32)(QualitySettings.activeColorSpace==ColorSpace.Linear?color.linear:color)};
            cursor=(cursor+1)%drops.Length;
        }
        internal void Show(double now)
        {
            if(activeCount==0)return;
            vertices.Clear();colors.Clear();indices.Clear();
            for(int i=0;i<drops.Length;i++)
            {
                ref var drop=ref drops[i];if(!drop.Active)continue;
                float age=(float)(now-drop.Born);
                if (drop.Kind == 2)
                {
                    // Cozy rising warm steam curl from hot-spring soaked character
                    float life = Mathf.Max(0.4f, drop.VyPixels);
                    if (age < 0f || age > life) { drop.Active = false; activeCount--; continue; }
                    float u = age / life;
                    float rise = Mathf.Round(drop.FloorPixels * Mathf.Pow(u, 0.82f));
                    float phase = u * 5.0f + drop.VxPixels;
                    float sway = Mathf.Round(Mathf.Sin(phase) * (2.0f + u * 2.5f));
                    var pt = drop.Origin + drop.Right * sway + drop.Up * rise;
                    // Smooth fade-in and fade-out envelope
                    float env = Mathf.Sin(u * Mathf.PI);
                    byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(drop.Color.a * env), 0, 255);
                    if (a == 0) continue;
                    // Draw a delicate 3-segment curling vertical wisp (not a boxy crumb!)
                    var mainCol = drop.Color; mainCol.a = a;
                    var softCol = drop.Color; softCol.a = (byte)(a * 2 / 3);
                    float curl = Mathf.Round(Mathf.Cos(phase) * 1.1f);
                    // Lower tail, mid puff, upper curl tip
                    Quad(pt - drop.Right * (0.5f + curl) - drop.Up * 2f, drop.Right * 2f, drop.Up * 2f, softCol);
                    Quad(pt - drop.Right * 1.5f, drop.Right * 3f, drop.Up * 3f, mainCol);
                    Quad(pt + drop.Right * (curl - 0.5f) + drop.Up * 3f, drop.Right * 2f, drop.Up * 2f, softCol);
                    continue;
                }
                if (drop.Kind == 1 || drop.VxPixels != 0f || drop.VyPixels != 0f)
                {
                    // Parabolic outward splash arc (for beastfolk rain shake-off!)
                    const float g = 340f;
                    float disc = drop.VyPixels * drop.VyPixels + 2f * g * drop.FloorPixels;
                    float impact = (drop.VyPixels + Mathf.Sqrt(Mathf.Max(0f, disc))) / g;
                    if (age < 0f || age > impact + 0.14f || age > 1.2f) { drop.Active = false; activeCount--; continue; }
                    float t = Mathf.Min(age, impact);
                    float dx = Mathf.Round(drop.VxPixels * t);
                    float dy = Mathf.Round(drop.VyPixels * t - 0.5f * g * t * t);
                    if (dy < -drop.FloorPixels) dy = -drop.FloorPixels;
                    var point = drop.Origin + drop.Right * dx + drop.Up * dy;
                    if (age < impact)
                    {
                        Quad(point, drop.Right * 2f, drop.Up * 2f, drop.Color);
                        var glint = drop.Color; glint.r = (byte)Math.Min(255, glint.r + 50); glint.g = (byte)Math.Min(255, glint.g + 35);
                        Quad(point + drop.Up, drop.Right, drop.Up, glint);
                    }
                    else
                    {
                        float spread = 1f + Mathf.Floor((age - impact) * 20f);
                        Quad(point - drop.Right * spread, drop.Right, drop.Up, drop.Color);
                        Quad(point + drop.Right * spread, drop.Right, drop.Up, drop.Color);
                    }
                    continue;
                }
                float dripImpact=(-12+Mathf.Sqrt(144+680*drop.FloorPixels))/340;
                if(age<0||age>dripImpact+.14f||age>1.3f){drop.Active=false;activeCount--;continue;}
                float fall=Mathf.Min(drop.FloorPixels,Mathf.Round(age*12+age*age*170));
                var dPoint=drop.Origin-drop.Up*fall;
                if(age<dripImpact)
                {
                    Quad(dPoint,drop.Right,drop.Up*2,drop.Color);
                    var glint=drop.Color;glint.r=(byte)Math.Min(255,glint.r+42);glint.g=(byte)Math.Min(255,glint.g+30);
                    Quad(dPoint+drop.Up,drop.Right,drop.Up,glint);
                }
                else
                {
                    float spread=1+Mathf.Floor((age-dripImpact)*18);
                    Quad(dPoint-drop.Right*spread,drop.Right,drop.Up,drop.Color);
                    Quad(dPoint+drop.Right*spread,drop.Right,drop.Up,drop.Color);
                }
            }
            renderer.enabled=vertices.Count>0;
            mesh.Clear();if(vertices.Count==0)return;
            mesh.SetVertices(vertices);mesh.SetColors(colors);mesh.SetTriangles(indices,0,true);
        }
        private void Quad(Vector3 point,Vector3 right,Vector3 up,Color32 color)
        {
            int n=vertices.Count;
            vertices.Add(point);vertices.Add(point+right);vertices.Add(point+right+up);vertices.Add(point+up);
            for(int i=0;i<4;i++)colors.Add(color);
            indices.Add(n);indices.Add(n+1);indices.Add(n+2);indices.Add(n);indices.Add(n+2);indices.Add(n+3);
        }
#if UNITY_EDITOR
        internal static Vector2[] FindEdges(Sprite sprite,out float floor,out float bodyHeight)
        {
            var rect=sprite.textureRect;int width=(int)rect.width,height=(int)rect.height;
            var pixels=sprite.texture.GetPixels((int)rect.x,(int)rect.y,width,height);
            int bottom=height,top=0;
            for(int i=0;i<pixels.Length;i++)if(pixels[i].a>=.5f){bottom=Math.Min(bottom,i/width);top=Math.Max(top,i/width);}
            floor=(bottom-sprite.pivot.y)/sprite.pixelsPerUnit;
            bodyHeight=Math.Max(0,top-bottom+1)/sprite.pixelsPerUnit;
            var candidates=new List<Vector2>();
            for(int y=bottom+(top-bottom)/4;y<top;y++)for(int x=1;x<width-1;x++)
                if(y>0 && pixels[y*width+x].a>=.5f && pixels[(y-1)*width+x].a<.5f)
                    candidates.Add((new Vector2(x+.5f,y+.5f)-sprite.pivot)/sprite.pixelsPerUnit);
            var result=new Vector2[Math.Min(12,candidates.Count)];
            for(int i=0;i<result.Length;i++)result[i]=candidates[i*candidates.Count/result.Length];
            return result;
        }
#endif
        public void Dispose()
        {UnityEngine.Object.Destroy(root);UnityEngine.Object.Destroy(mesh);UnityEngine.Object.Destroy(material);}
    }
}
