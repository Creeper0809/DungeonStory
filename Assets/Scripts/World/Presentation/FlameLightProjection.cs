using System;
using System.Collections.Generic;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEngine;
using WorldGrid = DungeonStory.World.Spatial.Grid;

namespace DungeonStory.World.Presentation
{
    // Cached cosmetic modulation; environmental light and visibility retain their own authority.
    internal sealed class FlameLightProjection : IDisposable
    {
        private struct Source
        {
            internal string Id;
            internal CellCoord Cell;
            internal FacilityArtCatalogSO.Entry Art;
            internal bool Active;
        }
        private readonly WorldGrid grid;
        private readonly Dictionary<string,FacilityArtCatalogSO.Entry> art;
        private readonly List<Source> sources=new();
        private readonly Texture2D texture;
        private readonly Color[] coefficients;
        private readonly float[] weights;
        private FacilitySystem owner;
        private long layout=-1,operation=-1,topology=-1;
        private bool hasLight;
        internal FlameLightProjection(WorldGrid grid)
        {
            this.grid=grid;
            var catalog=Resources.Load<FacilityArtCatalogSO>("FacilityArtCatalog");
            art=catalog?catalog.Compile():new Dictionary<string,FacilityArtCatalogSO.Entry>();
            texture=new Texture2D(grid.Width,grid.Height,TextureFormat.RGBAFloat,false,true)
                {name="Flame light modulation",filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            coefficients=new Color[grid.CellCount];weights=new float[grid.CellCount];
        }
        internal void Bind(FacilitySystem facilities)
        {
            bool rebuild=topology!=grid.Revision;
            if(!ReferenceEquals(owner,facilities) || layout!=facilities.LayoutRevision)
            {
                owner=facilities;layout=facilities.LayoutRevision;sources.Clear();
                foreach(var node in facilities.Snapshots)
                    if(art.TryGetValue(node.Definition.Id,out var entry) && entry.Flame)
                        sources.Add(new Source{Id=node.Id,Cell=node.Cell,Art=entry,Active=entry.IsActive(node)});
                rebuild=true;
            }
            if(operation!=facilities.OperationRevision)
            {
                operation=facilities.OperationRevision;
                for(int i=0;i<sources.Count;i++)
                {
                    var source=sources[i];
                    bool active=facilities.TryGetSnapshot(source.Id,out var node) && source.Art.IsActive(node);
                    if(active==source.Active)continue;
                    source.Active=active;sources[i]=source;rebuild=true;
                }
            }
            if(rebuild){Rebuild();topology=grid.Revision;}
            Shader.SetGlobalTexture("_DungeonFlameField",texture);
            Shader.SetGlobalFloat("_DungeonFlameEnabled",hasLight?1:0);
            Shader.SetGlobalVector("_DungeonFlameRhythm",FacilityFlameStyleSO.Rhythm(facilities.SimulatedSeconds));
        }
        private void Rebuild()
        {
            bool active = false;
            for (int i = 0; i < sources.Count; i++) active |= sources[i].Active;
            if (!active)
            {
                // The shader disables this field. Its old texture is harmless and
                // is rebuilt before the next active flame is published.
                hasLight = false;
                return;
            }
            Array.Clear(coefficients,0,coefficients.Length);Array.Clear(weights,0,weights.Length);hasLight=false;
            foreach(var source in sources)
            {
                if(!source.Active)continue;
                var style=source.Art.Flame;
                float radius=style.LightFlickerRadius;
                int extent=Mathf.CeilToInt(radius);
                Vector4 phase=FacilityFlameStyleSO.Phase(FacilityFlameStyleSO.Seed(source.Id));
                for(int y=Math.Max(0,source.Cell.Y-extent);y<=Math.Min(grid.Height-1,source.Cell.Y+extent);y++)
                    for(int x=Math.Max(0,source.Cell.X-extent);x<=Math.Min(grid.Width-1,source.Cell.X+extent);x++)
                    {
                        float distance=Vector2.Distance(new Vector2(x,y),new Vector2(source.Cell.X,source.Cell.Y));
                        if(distance>=radius || !grid.CanObserveCell(source.Cell,new CellCoord(x,y)))continue;
                        float weight=1-Mathf.SmoothStep(0,1,distance/radius);
                        int i=y*grid.Width+x;
                        coefficients[i]+=(Color)(phase*(weight*style.LightFlicker));weights[i]+=weight;
                        hasLight|=style.LightFlicker>0;
                    }
            }
            // Overlapping flames blend their rhythms; adding torches never amplifies flicker beyond the profile.
            for(int i=0;i<coefficients.Length;i++)coefficients[i]/=Mathf.Max(1,weights[i]);
            texture.SetPixels(coefficients);texture.Apply(false,false);
        }
        public void Dispose()
        {
            if(Application.isPlaying)UnityEngine.Object.Destroy(texture);else UnityEngine.Object.DestroyImmediate(texture);
        }
    }
}
