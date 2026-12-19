using System.Collections.Generic;
using DungeonStory.World.Construction;
using DungeonStory.World.Exploration;
using DungeonStory.World.Spatial;

namespace DungeonStory.World.Presentation
{
    internal enum LocalMapSiteKind { Facility, Resource, Ore, Work }

    internal readonly struct LocalMapSite
    {
        internal readonly CellCoord Cell;
        internal readonly LocalMapSiteKind Kind;
        internal readonly string Label;

        internal LocalMapSite(CellCoord cell, LocalMapSiteKind kind, string label)
        { Cell = cell; Kind = kind; Label = label; }
    }

    internal sealed class LocalMapSites
    {
        private readonly List<SurveyOrderSnapshot> surveys = new();

        internal void Collect(GridWorldBehaviour host, string coreId, List<LocalMapSite> destination)
        {
            destination.Clear();
            var world = host.World;
            if (world == null) return;
            var content = host.Definition.Content;
            var facilities = world.Facilities.Snapshots;
            for (int i = 0; i < facilities.Count; i++)
            {
                var facility = facilities[i];
                if (facility.Id == coreId || !LocalExplorationVisibility.CanInspect(world, facility.Cell)) continue;
                string label = "시설";
                if (content != null && content.TryReadFacilityLabel(facility.Definition.Id, out var name, out _)) label = name;
                destination.Add(new LocalMapSite(facility.Cell, LocalMapSiteKind.Facility, label));
            }

            var ground = world.Construction.Ground;
            var nodes = ground.NodeSnapshots;
            for (int i = 0; i < nodes.Count; i++)
            {
                var node = nodes[i];
                // An authored order is the player's own information even behind fog.
                // Its marker deliberately reveals no current resource or quantity.
                if (node.OrderedUnits > 0)
                    destination.Add(new LocalMapSite(node.Cell, LocalMapSiteKind.Work,
                        node.ExcavatesTerrain ? "굴착 지시" : "채취 지시"));
                if (!LocalExplorationVisibility.CanInspect(world, node.Cell) || node.Units <= 0) continue;
                bool mineral = DungeonResourceSiteView.IsMineral(world, node.Item);
                if (node.ExcavatesTerrain && !mineral) continue;
                string label = content != null ? content.HarvestDisplayName(node.DefinitionId) : mineral ? "광맥" : "채집 자원";
                destination.Add(new LocalMapSite(node.Cell, mineral ? LocalMapSiteKind.Ore : LocalMapSiteKind.Resource, label));
            }

            // Springs and extractor deposits share the same exposed-face contract as the scene view.
            var sources = world.NaturalResourceSites;
            for (int i = 0; i < sources.Count; i++)
            {
                var source = sources[i];
                if (!DungeonResourceSiteView.TryReadSurface(world.Grid, source, out var surface) ||
                    !LocalExplorationVisibility.CanInspect(world, surface)) continue;
                if (ground.TryReadNode(source.Cell, out var node) && node.Item == source.ResourceKind) continue;
                bool liquid = source.EmitsLiquid || source.PumpOnlyLiquid;
                bool mineral = !liquid && DungeonResourceSiteView.IsMineral(world, source.ResourceKind);
                destination.Add(new LocalMapSite(surface, mineral ? LocalMapSiteKind.Ore : LocalMapSiteKind.Resource,
                    host.Definition.ItemDisplayName(source.ResourceKind)));
            }

            var plans = ground.PendingExcavationPlans;
            for (int i = 0; i < plans.Count; i++)
                destination.Add(new LocalMapSite(plans[i], LocalMapSiteKind.Work, "굴착 계획"));

            var sites = world.Construction.SiteSnapshots;
            for (int i = 0; i < sites.Count; i++)
            {
                var site = sites[i];
                if (site.IsCancelled || site.Id == coreId) continue;
                string label = site.Kind switch
                {
                    ConstructionProjectKind.Repair => "수리 중",
                    ConstructionProjectKind.Rebuild => "재건 중",
                    ConstructionProjectKind.Demolish => "철거 중",
                    _ => "건설 중"
                };
                destination.Add(new LocalMapSite(site.Cell, LocalMapSiteKind.Work, label));
            }

            if (world.Exploration == null) return;
            world.Exploration.CopySurveyOrders(surveys);
            for (int i = 0; i < surveys.Count; i++)
                if (surveys[i].Destination is { } cell)
                    destination.Add(new LocalMapSite(cell, LocalMapSiteKind.Work, "조사 중"));
            surveys.Clear();
        }
    }
}
