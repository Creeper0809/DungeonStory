using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    // Cosmetic emitters share atlas pages and the world's existing particle pools.
    internal sealed class FacilityFlameView : IDisposable
    {
        private sealed class Emitter
        {
            internal FacilityFlameStyleSO Style;
            internal Vector2 Base;
            internal float Pixel;
            internal int Seed;
            internal bool Seen,Active;
            internal double EmberAt,SmokeAt;
        }
        private readonly Dictionary<string,Emitter> emitters=new(StringComparer.Ordinal);
        private readonly List<string> removed=new();
        private readonly ItemSpriteBatch sprites,glows;
        private FacilitySystem owner;
        private double lastTime=-1;
        internal FacilityFlameView(Transform parent)
        {
            sprites=new ItemSpriteBatch(parent,"Facility fire atlas",emissive:true);
            glows=new ItemSpriteBatch(parent,"Facility flame glow",additive:true);
        }
        internal void Begin(FacilitySystem system)
        {
            if(!ReferenceEquals(owner,system)){owner=system;emitters.Clear();lastTime=-1;}
            foreach(var emitter in emitters.Values)emitter.Seen=false;
        }
        internal void Add(in FacilitySnapshot node,FacilityArtCatalogSO.Entry art,Vector2 foot)
        {
            if(!art.Flame)return;
            if(!emitters.TryGetValue(node.Id,out var emitter))
            {
                emitters.Add(node.Id,emitter=new Emitter{Seed=FacilityFlameStyleSO.Seed(node.Id)});
            }
            emitter.Seen=true;emitter.Active=art.IsActive(node);emitter.Style=art.Flame;
            emitter.Pixel=1/art.PixelsPerCell;emitter.Base=foot+art.Flame.BasePixels*emitter.Pixel;
        }
        internal void End()
        {
            removed.Clear();foreach(var pair in emitters)if(!pair.Value.Seen)removed.Add(pair.Key);
            foreach(var id in removed)emitters.Remove(id);
        }
        internal void Tick(double now,Matrix4x4 mapping,WorldParticleView particles)
        {
            bool advancing=lastTime>=0 && now>lastTime;lastTime=now;
            sprites.Begin();glows.Begin();
            foreach(var emitter in emitters.Values)
            {
                if(!emitter.Active)continue;
                var style=emitter.Style;float pixel=emitter.Pixel;
                float phase=emitter.Seed*.17f;
                float pulse=FacilityFlameStyleSO.Pulse(now,emitter.Seed);
                var heart=emitter.Base+new Vector2(0,9)*pixel;
                glows.Add(style.Glow,heart,pixel,.119f,new Color(1,.62f,.23f,style.GlowOpacity*pulse),mapping);
                sprites.Add(style.Frame(now,emitter.Seed),emitter.Base,pixel,.121f,new Color(pulse,pulse,pulse,1),mapping);
                if(!advancing)continue;
                if(now>=emitter.EmberAt)
                {
                    emitter.EmberAt=now+style.EmberInterval*(.8f+.4f*pulse);
                    particles?.Flame(heart+new Vector2(Mathf.Sin((float)now*2+phase)*4,7)*pixel,false);
                }
                if(now>=emitter.SmokeAt)
                {
                    emitter.SmokeAt=now+style.SmokeInterval*(.8f+.4f*pulse);
                    particles?.Flame(heart+new Vector2(0,17)*pixel,true);
                }
            }
            sprites.End();glows.End();
        }
        public void Dispose(){sprites.Dispose();glows.Dispose();}
    }
}
