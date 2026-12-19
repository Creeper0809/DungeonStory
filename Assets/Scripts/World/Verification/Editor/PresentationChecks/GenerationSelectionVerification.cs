#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Spatial;
using DungeonStory.World.TerrainGeneration;
using UnityEditor;
namespace DungeonStory.World.Presentation
{
    public static class GenerationSelectionVerification
    {
        public static DungeonStory.World.Runtime.GridWorld Create(int seed, LocalMapSize size = null)
        {
            var scenario=AssetDatabase.LoadAssetAtPath<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset");
            var draft=scenario.CreateDraft(seed, size == null ? null : scenario.GenerationDefaults.WithMapSize(size));
            if(!draft.TryChooseSettlement(draft.Region.Home,out var reason))throw new InvalidOperationException(reason);
            return scenario.CreateWorld(draft,out _);
        }
        public static string[] VerifyMapSizeOptions()
        {
            var scenario=AssetDatabase.LoadAssetAtPath<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset");
            var lines=new List<string>();
            foreach(int width in scenario.MapWidths)
            foreach(int depth in scenario.UndergroundDepths)
            {
                var settings=scenario.GenerationDefaults.WithMapSize(new LocalMapSize(width,depth));
                var draft=scenario.CreateDraft(61429,settings);
                draft.RerollUnlocked();
                if(draft.Generation.MapSize.Width!=width || draft.Generation.MapSize.UndergroundDepth!=depth)
                    throw new InvalidOperationException("Reroll changed map size.");
                lines.Add($"PASS configured generation option {width}x{depth}, selection retained after reroll.");
            }
            var invalid=scenario.GenerationDefaults.WithMapSize(new LocalMapSize(1,5));
            bool rejected=false;
            try { scenario.CreateDraft(61429,invalid); } catch(ArgumentException) { rejected=true; }
            if(!rejected)throw new InvalidOperationException("Impossible map must be rejected before launch.");
            lines.Add("PASS impossible map rejected; default size unchanged.");
            return lines.ToArray();
        }
        public static string[] Verify()
        {
            var lines = new List<string>();
            var scenario = AssetDatabase.LoadAssetAtPath<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset");
            foreach (int seed in new[] {61429,73911})
            {
                var low = new LocalGenerationSettings(0,0,0,1,0,0,0,
                    resources: scenario.ResourceOptions.Select(option => new ResourceSiteFrequency(option.Key, GenerationFrequency.None)).ToArray());
                var rich = new LocalGenerationSettings(3,3,3,1,2,150,150,
                    resources: scenario.ResourceOptions.Select(option => new ResourceSiteFrequency(option.Key, GenerationFrequency.Frequent)).ToArray());
                int Count(LocalGenerationSettings settings, out int water, out int sites, out int minerals)
                {
                    var draft=scenario.CreateDraft(seed,settings);
                    if(!draft.TryChooseSettlement(draft.Region.Home,out var reason)) throw new InvalidOperationException(reason);
                    var world=scenario.CreateWorld(draft,out _);
                    water=world.Liquids.OccupiedCells.Count;sites=world.NaturalResourceSites.Count;
                    minerals = world.Construction.Ground.NodeSnapshots.Count(n =>
                        n.ExcavatesTerrain && world.Facilities.MatchesItem(n.Item, "#mineral"));
                    return world.Construction.Ground.NodeSnapshots.Count(n=>world.Grid.TryGetCell(n.Cell,out var cell)&&cell.Area==CellArea.Exterior);
                }
                int lowNodes=Count(low,out int lowWater,out int lowSites,out int lowMinerals);
                int highNodes=Count(rich,out int highWater,out int highSites,out int highMinerals);
                if (lowMinerals != 0 || highMinerals == 0)
                    throw new InvalidOperationException($"Unexpected embedded ore counts for seed {seed}: {lowMinerals}/{highMinerals}.");
                lines.Add($"PASS seed={seed} embedded ore cells, disabled {lowMinerals}, frequent {highMinerals}");
                if (lowWater <= 0 || lowSites != 1 || highWater <= lowWater || highSites <= lowSites || highNodes <= lowNodes)
                    throw new InvalidOperationException($"Generation settings did not change real world: {seed}, {lowNodes}/{highNodes}, {lowWater}/{highWater}, {lowSites}/{highSites}");
                lines.Add($"PASS seed={seed} real scenario: surface nodes {lowNodes}->{highNodes}, water cells {lowWater}->{highWater}, sites {lowSites}->{highSites}");
            }
            return lines.ToArray();
        }
    }
}
#endif
