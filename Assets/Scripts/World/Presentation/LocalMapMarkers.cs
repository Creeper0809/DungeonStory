using System;
using System.Collections.Generic;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;

namespace DungeonStory.World.Presentation
{
    internal enum LocalMapLayer { Landmarks=1, People=2, Buildings=4, Resources=8, Work=16, Danger=32, Ores=64 }
    internal enum LocalPinKind { Core, Resident, Building, Resource, Ore, Work, Invader, Scout, Downed, Hit }

    internal readonly struct LocalMapPin
    {
        internal readonly Vector2 Position;
        internal readonly LocalPinKind Kind;
        internal readonly string Label;
        internal readonly string Activity;
        internal LocalMapPin(CellCoord cell, LocalPinKind kind, string label, string activity=null)
        {
            Position = new Vector2(cell.X+.5f,cell.Y+.5f);
            Kind=kind; Label=label; Activity=activity;
        }

        internal LocalMapLayer Layer => Kind switch
        {
            LocalPinKind.Core => LocalMapLayer.Landmarks,
            LocalPinKind.Resident => LocalMapLayer.People,
            LocalPinKind.Building => LocalMapLayer.Buildings,
            LocalPinKind.Ore => LocalMapLayer.Ores,
            LocalPinKind.Resource => LocalMapLayer.Resources,
            LocalPinKind.Work => LocalMapLayer.Work,
            _ => LocalMapLayer.Danger
        };
        internal Color32 Color => Tint(Kind);
        internal static Color32 Tint(LocalPinKind kind) => kind switch
        {
            LocalPinKind.Core => new Color32(224,158,255,255),
            LocalPinKind.Resident => new Color32(117,255,223,255),
            LocalPinKind.Building => new Color32(249,223,168,255),
            LocalPinKind.Resource => new Color32(185,220,99,255),
            LocalPinKind.Ore => new Color32(148,196,255,255),
            LocalPinKind.Work => new Color32(255,173,58,255),
            LocalPinKind.Scout => new Color32(255,204,111,255),
            LocalPinKind.Downed => new Color32(155,125,118,255),
            LocalPinKind.Hit => new Color32(255,120,67,255),
            _ => new Color32(255,74,86,255)
        };
    }

    // Only recent hit locations are transient. Terrain knowledge lives in the world.
    internal sealed class LocalMapMarkers : IDisposable
    {
        private readonly LocalMapSites sites = new();
        private readonly List<LocalMapSite> points = new();
        private readonly List<(string id, CellCoord cell, float until)> hits = new();
        private GridWorld world;
        internal readonly List<LocalMapPin> Pins = new();
        internal string HitText { get; private set; }
        internal int VisibleInvaders { get; private set; }
        internal bool RaidActive { get; private set; }
        internal bool Dirty { get; private set; }

        internal void Bind(GridWorld source)
        {
            if (world==source) return;
            Dispose();
            world=source;
            if (world != null) world.ResidentHit+=OnHit;
            Dirty=true;
        }

        private void OnHit(string id, CellCoord cell)
        {
            for(int i=hits.Count-1;i>=0;i--)
                if(hits[i].id==id) hits.RemoveAt(i);
            hits.Add((id,cell,Time.unscaledTime+6f));
            Dirty=true;
        }

        internal void Refresh(GridWorldBehaviour host,string coreId,bool detailed)
        {
            Dirty=false;
            Pins.Clear();
            if (detailed)
            {
                sites.Collect(host,coreId,points);
                foreach (var site in points)
                    if (site.Kind!=LocalMapSiteKind.Work)
                        Pins.Add(new LocalMapPin(site.Cell,site.Kind switch
                        {
                            LocalMapSiteKind.Facility => LocalPinKind.Building,
                            LocalMapSiteKind.Ore => LocalPinKind.Ore,
                            _ => LocalPinKind.Resource
                        },site.Label));
                foreach (var site in points)
                    if (site.Kind==LocalMapSiteKind.Work)
                        Pins.Add(new LocalMapPin(site.Cell,LocalPinKind.Work,site.Label));
            }
            if (!string.IsNullOrEmpty(coreId) && world.Facilities.TryGetSnapshot(coreId,out var core))
                Pins.Add(new LocalMapPin(core.Cell,LocalPinKind.Core,"던전석"));

            var residents=world.Residents.EnrolledResidents;
            for (int i=0;i<residents.Count;i++)
            {
                string id=residents[i];
                if (!world.TryReadHomeResident(id,out var cell,out var resident)) continue;
                Pins.Add(new LocalMapPin(cell,LocalPinKind.Resident,world.CharacterDisplayName(id),
                    string.IsNullOrEmpty(resident.SelfCareStatus) ? resident.ActivityLabel : resident.SelfCareStatus));
            }
            VisibleInvaders=0;
            RaidActive=false;
            for(int i=0;i<world.Defense.ActiveCount;i++)
            {
                var enemy=world.Defense.ReadInvader(i);
                if (!enemy.IsDowned && !enemy.IsScout) RaidActive=true;
                var cell=enemy.Cell;
                if (!world.Grid.Contains(cell) || !LocalExplorationVisibility.CanInspect(world,cell)) continue;
                if (enemy.IsDowned) Pins.Add(new LocalMapPin(cell,LocalPinKind.Downed,"쓰러진 침입자"));
                else if (enemy.IsScout) Pins.Add(new LocalMapPin(cell,LocalPinKind.Scout,"정찰병"));
                else
                {
                    VisibleInvaders++;
                    Pins.Add(new LocalMapPin(cell,LocalPinKind.Invader,"침입자"));
                }
            }

            for (int i=hits.Count-1;i>=0;i--)
            {
                var hit=hits[i];
                if (Time.unscaledTime>=hit.until || !world.Residents.TryRead(hit.id,out _))
                { hits.RemoveAt(i); continue; }
                Pins.Add(new LocalMapPin(hit.cell,LocalPinKind.Hit,world.CharacterDisplayName(hit.id),"피격"));
            }
            HitText=hits.Count==0 ? null : world.CharacterDisplayName(hits[hits.Count-1].id);
        }

        internal string Describe(Vector2 cell,float radius,int filters)
        {
            float best=radius*radius;
            LocalMapPin nearest=default;
            foreach(var pin in Pins)
            {
                if (((int)pin.Layer & filters)==0) continue;
                float distance=(pin.Position-cell).sqrMagnitude;
                if(distance>best) continue;
                best=distance; nearest=pin;
            }
            string where=$"({Mathf.FloorToInt(cell.x)}, {Mathf.FloorToInt(cell.y)})";
            if (nearest.Label==null) return where;
            string title=string.IsNullOrEmpty(nearest.Activity) ? nearest.Label : nearest.Label+" · "+nearest.Activity;
            if ((filters & (int)LocalMapLayer.People)!=0)
            {
                int count=0;
                string names=string.Empty;
                foreach (var pin in Pins)
                {
                    if (pin.Kind!=LocalPinKind.Resident || pin.Position!=nearest.Position) continue;
                    if (++count<=3) names=count==1 ? pin.Label : names+", "+pin.Label;
                }
                if (count>1)
                {
                    if (count>3) names+=" 외 "+(count-3)+"명";
                    if (nearest.Kind==LocalPinKind.Resident) title=names;
                    else if (nearest.Kind==LocalPinKind.Hit) title=names+"   /   "+nearest.Label+" 피격";
                    else title+="   /   "+names;
                }
            }
            return title+"   "+where;
        }

        public void Dispose()
        {
            if(world!=null) world.ResidentHit-=OnHit;
            world=null; hits.Clear(); Pins.Clear(); points.Clear();
            HitText=null; VisibleInvaders=0;
        }
    }
}
