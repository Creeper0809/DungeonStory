using System;
using System.Collections.Generic;
using DungeonStory.World.Cultivation;
using DungeonStory.World.Inventory;
using UnityEngine;

namespace DungeonStory.World.Content
{
    [CreateAssetMenu(menuName = "DungeonStory/World/Cultivation/Crop")]
    public sealed class CropDefinitionSO : ScriptableObject
    {
        [Serializable] private struct Material { public WorldItemSO item; public int units; }
        [Serializable] private struct Stage { public string key; public double seconds; }
        [Serializable] private struct Visual { public string stage; public WorldSymbolProfileSO appearance; public Vector2 size; }
        [SerializeField, WorldContentIdentity] private string id;
        [SerializeField] private string displayName;
        [SerializeField] private ResearchProjectSO requiredResearch;
        [SerializeField] private Material[] seeds = Array.Empty<Material>(), harvest = Array.Empty<Material>();
        [SerializeField] private Stage[] stages = Array.Empty<Stage>();
        [SerializeField] private CropGrowthRuleSO[] growthRules = Array.Empty<CropGrowthRuleSO>();
        [SerializeField] private WorldItemSO waterItem;
        [Tooltip("Pipe fluid. Unassigned preserves the existing waterItem fluid for older crop assets.")]
        [SerializeField] private WorldItemSO pipeWater;
        [SerializeField] private int waterUnits = 1;
        [SerializeField] private double waterGain = .5, waterThreshold = .25, waterLossPerSecond = .001;
        [SerializeField] private double sowWork = 1, waterWork = 1, harvestWork = 1, ripeSeconds = 60;
        [SerializeField] private string regrowStage;
        [SerializeField] private CharacterPerformanceSO workFormula;
        [SerializeField] private Visual[] visuals = Array.Empty<Visual>();
        public string Id => WorldContentKey.Require(id, name);
        public bool TryReadVisual(string stage, out WorldSymbolProfileSO appearance, out Vector2 size)
        {
            foreach (var visual in visuals)
                if (visual.stage == stage) { appearance = visual.appearance; size = visual.size; return appearance != null; }
            appearance = null; size = default; return false;
        }

        internal CropDefinition Compile(Func<WorldItemSO, string> requireItem,
            Func<EnvironmentChannelSO, string> requireChannel, Func<CharacterPerformanceSO, string> requireFormula, Func<ResearchProjectSO, string> requireResearch = null)
        {
            InventoryStack[] Materials(Material[] rows)
            {
                if (rows == null) throw new ArgumentException("Missing crop material list on " + name);
                return Array.ConvertAll(rows, row => new InventoryStack(ResolveItem(row.item), row.units));
            }
            string ResolveItem(WorldItemSO item) => item != null ? requireItem(item) : throw new ArgumentException("Missing crop item on " + name);
            if (stages == null || growthRules == null) throw new ArgumentException("Missing crop stages or rules on " + name);
            if (visuals == null) throw new ArgumentException("Missing crop visuals on " + name);
            var shown = new HashSet<string>(StringComparer.Ordinal);
            foreach (var visual in visuals)
            {
                bool known = visual.stage == CropDefinition.RipeStage || Array.Exists(stages, s => s.key == visual.stage);
                if (!known || !shown.Add(visual.stage) || visual.appearance == null || !float.IsFinite(visual.size.x) || !float.IsFinite(visual.size.y) ||
                    visual.size.x <= 0 || visual.size.y <= 0) throw new ArgumentException("Invalid crop-stage appearance on " + name);
            }
            if (workFormula != null && !workFormula.IsWorkSpeed) throw new ArgumentException("Crop work formula must provide work speed: " + name);
            return new CropDefinition(Id, displayName, Materials(seeds), Materials(harvest),
                Array.ConvertAll(stages, stage => new CropStage(stage.key, stage.seconds)),
                Array.ConvertAll(growthRules, rule => rule != null ? rule.Compile(requireChannel) : throw new ArgumentException("Missing crop growth rule on " + name)),
                ResolveItem(waterItem), waterUnits, waterGain, waterThreshold, waterLossPerSecond,
                sowWork, waterWork, harvestWork, ripeSeconds, string.IsNullOrEmpty(regrowStage) ? null : regrowStage,
                workFormula != null ? requireFormula(workFormula) : null,
                requiredResearch ? (requireResearch ?? throw new ArgumentException("Missing research catalog for crop " + name))(requiredResearch) : null, requiredResearch ? requiredResearch.Label : null, pipeWater ? ResolveItem(pipeWater) : null);
        }
    }
}
