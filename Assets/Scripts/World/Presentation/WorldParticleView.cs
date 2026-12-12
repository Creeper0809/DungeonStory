using System;
using System.Collections.Generic;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Presentation
{
    // Shared native particle pools. Only cosmetic lifetimes and emitter cadence live here.
    internal sealed class WorldParticleView : IDisposable
    {
        private readonly GridWorld world;
        private readonly GridWorldBehaviour host;
        private readonly GridCoordinates coordinates;
        private readonly WorldParticleStyleSO style;
        private readonly GameObject root;
        private readonly ParticleSystem[] pools=new ParticleSystem[7];
        private readonly Material material,emissiveMaterial;
        private readonly Texture2D texture;
        private readonly Dictionary<string,double> steamTimes=new(StringComparer.Ordinal);
        private readonly List<string> expired=new();
        private double lastTime,nextCleanup;
        private uint random=0x7a31b493;
        private bool visible=true;
        internal WorldParticleView(GridWorld world,GridWorldBehaviour host,Transform parent,GridCoordinates coordinates,WorldParticleStyleSO style)
        {
            this.world=world;this.host=host;this.coordinates=coordinates;this.style=style;
            lastTime=world.Facilities.SimulatedSeconds;
            root=new GameObject("Living pixel particles"){layer=parent.gameObject.layer};root.transform.SetParent(parent,false);
            texture=new Texture2D(8,8,TextureFormat.RGBA32,false){name="Pixel puff mask",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            var mask=new Color32[64];
            for(int y=0;y<8;y++)for(int x=0;x<8;x++)
            { int dx=Math.Abs(x*2-7),dy=Math.Abs(y*2-7);mask[y*8+x]=new Color32(255,255,255,(byte)(dx+dy<=10?255:0)); }
            texture.SetPixels32(mask);texture.Apply(false,true);
            var shader=Resources.Load<Shader>("WorldPixelParticles");
            if(!shader)throw new InvalidOperationException("Missing WorldPixelParticles shader.");
            material=new Material(shader){mainTexture=texture,name="Living pixel particles"};
            material.SetFloat("_PixelSize",style.PixelSize*coordinates.CellWidth);
            emissiveMaterial=new Material(material){name="Ember pixels"};emissiveMaterial.SetFloat("_Emission",1);
            string[] names={"Soil puffs","Floor flecks","Snow powder","Foot splashes","Cooking steam","Fire embers","Fire smoke"};
            var fade=new Gradient();fade.SetKeys(new[]{new GradientColorKey(Color.white,0),new GradientColorKey(Color.white,1)},
                new[]{new GradientAlphaKey(.65f,0),new GradientAlphaKey(1,.12f),new GradientAlphaKey(0,1)});
            for(int i=0;i<pools.Length;i++)
            {
                var go=new GameObject(names[i]){layer=parent.gameObject.layer};go.transform.SetParent(root.transform,false);
                var ps=go.AddComponent<ParticleSystem>();ps.Stop(true,ParticleSystemStopBehavior.StopEmittingAndClear);pools[i]=ps;
                // Emission is command-only; a reusable pool must survive the system duration.
                var main=ps.main;main.playOnAwake=false;main.loop=true;main.simulationSpace=ParticleSystemSimulationSpace.World;
                main.maxParticles=style.Capacity;main.cullingMode=ParticleSystemCullingMode.AlwaysSimulate;main.startRotation=0;
                var emission=ps.emission;emission.enabled=false;var shape=ps.shape;shape.enabled=false;
                var color=ps.colorOverLifetime;color.enabled=true;color.color=fade;
                var size=ps.sizeOverLifetime;size.enabled=true;
                var scaling=style.Read(i).SizeOverLifetime;
                size.size=new ParticleSystem.MinMaxCurve(1,AnimationCurve.Linear(0,scaling.x,1,scaling.y));
                var force=ps.forceOverLifetime;force.enabled=true;force.space=ParticleSystemSimulationSpace.World;
                force.x=0;force.y=-style.Read(i).Gravity*coordinates.CellHeight;force.z=0;
                var renderer=ps.GetComponent<ParticleSystemRenderer>();renderer.sharedMaterial=i==5?emissiveMaterial:material;
                // Surface flecks sit above water/ripples, like the existing footprints.
                renderer.sortingOrder=i>=4?0:14;
                renderer.renderMode=ParticleSystemRenderMode.Billboard;renderer.alignment=ParticleSystemRenderSpace.View;
                renderer.shadowCastingMode=ShadowCastingMode.Off;renderer.receiveShadows=false;renderer.minParticleSize=0;renderer.maxParticleSize=.1f;
                ps.Simulate(0,false,true,false);
            }
        }
        internal void Tick(bool show)
        {
            double now=world.Facilities.SimulatedSeconds;float dt=(float)Math.Max(0,now-lastTime);lastTime=now;
            if(visible!=show){visible=show;root.SetActive(show);if(!show){foreach(var ps in pools)ps.Clear();steamTimes.Clear();}}
            if(!show || dt<=0)return;
            foreach(var ps in pools)if(ps.particleCount>0)ps.Simulate(dt,false,false,false);
            if(now<nextCleanup)return;nextCleanup=now+10;expired.Clear();
            foreach(var entry in steamTimes)if(now-entry.Value>10)expired.Add(entry.Key);
            foreach(var key in expired)steamTimes.Remove(key);
        }
        internal void Cooking(string actor,Vector2 surface)
        {
            if(!visible || !host.HomePresentationVisible || host.SimulationSpeed<=0)return;
            double now=world.Facilities.SimulatedSeconds;
            if(steamTimes.TryGetValue(actor,out double last) && now-last<style.SteamInterval)return;
            steamTimes[actor]=now;Emit(4,surface,0,1);
        }
        internal void Footstep(Vector2 foot,int kind,float direction,bool landing)
        { if(visible && host.HomePresentationVisible && host.SimulationSpeed>0)Emit(kind,foot,direction,landing?2:1); }
        internal void Flame(Vector2 point,bool smoke)
        { if(visible && host.HomePresentationVisible && host.SimulationSpeed>0)Emit(smoke?6:5,point,0,1); }
        private float Range(Vector2 range){random^=random<<13;random^=random>>17;random^=random<<5;return Mathf.Lerp(range.x,range.y,(random&65535)/65535f);}
        private void Emit(int kind,Vector2 point,float direction,int multiplier)
        {
            Vector3 origin=coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(point.x,point.y,kind>=4?.158f:-.016f));
            var camera=host.WorldCamera;if(!camera)return;var screen=camera.WorldToViewportPoint(origin);
            if(screen.z<0 || screen.x<-.03f || screen.x>1.03f || screen.y<-.03f || screen.y>1.03f)return;
            var profile=style.Read(kind);var ps=pools[kind];
            int count=Math.Min(profile.Count*multiplier,style.Capacity-ps.particleCount);
            for(int i=0;i<count;i++)
            {
                float vx=Range(profile.Horizontal)-(kind==4?0:direction*.07f),vy=Range(profile.Upward);
                float lifetime=profile.Lifetime*Range(new Vector2(.8f,1.2f));
                if(profile.Gravity>0)lifetime=Mathf.Min(lifetime,2*vy/profile.Gravity);
                var p=new ParticleSystem.EmitParams {
                    position=origin+coordinates.CellToWorld.MultiplyVector(new Vector3(Range(new Vector2(-.035f,.035f)),style.PixelSize,0)),
                    velocity=coordinates.CellToWorld.MultiplyVector(new Vector3(vx,vy,0)),
                    startLifetime=lifetime,startSize=Mathf.Round(Range(profile.Size))*style.PixelSize*coordinates.CellWidth,
                    startColor=profile.Color,rotation=0,angularVelocity=0,randomSeed=random };
                ps.Emit(p,1);
            }
        }
        public void Dispose(){root.SetActive(false);UnityEngine.Object.Destroy(root);UnityEngine.Object.Destroy(material);UnityEngine.Object.Destroy(emissiveMaterial);UnityEngine.Object.Destroy(texture);}
    }
}
