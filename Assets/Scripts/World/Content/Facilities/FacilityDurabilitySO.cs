using DungeonStory.World.Industry;
using UnityEngine;
using System;
using System.Collections.Generic;
using DungeonStory.World.Construction;

namespace DungeonStory.World.Content
{
    // Optional catalog rules. Explicit durability and core health take precedence.
    [Serializable]
    public sealed class FacilityDurabilityDefaults
    {
        [Serializable]
        private struct Material
        {
            public WorldItemSO item;
            [Min(0)] public int pointsPerUnit;
            public CombustionProfileSO combustion;
            public FacilityFrameStyle finish;
            [Min(.01f)] public double workFactor;
        }

        [Serializable]
        private struct FrameGroup
        {
            public FacilityBlueprintSO[] facilities;
            public WorldItemSO source;
            [Min(0)] public int fixedUnits;
            public WorldItemSO[] choices;
        }

        [SerializeField] private bool enabled;
        [SerializeField, Min(1)] private int basic = 40, storage = 60, production = 70, defense = 90;
        [SerializeField, Min(0)] private int otherMaterial = 10;
        [SerializeField] private Material[] materials = Array.Empty<Material>();

        [SerializeField] private FrameGroup[] frames = Array.Empty<FrameGroup>();

        internal FacilityDefinition AddFrameChoices(FacilityDefinition definition, FacilityFeatures features,
            ContentRelations relations, Vector2Int origin)
        {
            if (!enabled) return definition;
            if (frames == null) throw new ArgumentException("Missing structural material groups.");
            FrameGroup? selected = null;
            foreach (var group in frames)
            {
                if (group.facilities == null) throw new ArgumentException("Missing structural material group targets.");
                if (Array.IndexOf(group.facilities, features.Blueprint) < 0) continue;
                if (selected.HasValue) throw new ArgumentException("Duplicate frame group for " + definition.Id);
                selected = group;
            }
            if (!selected.HasValue) return definition;
            var frame = selected.Value;
            string source = relations.Item(frame.source);
            int units = definition.Construction.Quantity(source) - frame.fixedUnits;
            if (definition.Durability?.FromMaterials != true || frame.fixedUnits < 0 || units <= 0 ||
                frame.choices == null || frame.choices.Length < 2)
                throw new ArgumentException("Invalid structural material specification for " + definition.Id);

            var variants = new List<(string, FacilityFrameStyle, BuildSpecification,
                FacilityDurabilityDefinition, FacilityCombustionDefinition)>(frame.choices.Length);
            var existing = new HashSet<string>(StringComparer.Ordinal);
            var original = Lookup(frame.source);
            foreach (var item in frame.choices)
            {
                string key = relations.Item(item);
                if (!existing.Add(key)) throw new ArgumentException("Repeated frame material for " + definition.Id + ": " + key);
                var option = Lookup(item);
                var build = definition.Construction.WithFrameMaterial(source, units, key, option.workFactor / original.workFactor);
                var durability = definition.Durability;
                var fire = definition.Combustion;
                if (key != source)
                    (durability, fire) = Evaluate(features, build, relations, origin, durability.UsesMaterialFuel ? null : fire);
                variants.Add((key, option.finish, build, durability, fire));
            }
            return definition.WithFrames(source, units, variants);

            Material Lookup(WorldItemSO item)
            {
                foreach (var entry in materials)
                    if (entry.item == item && entry.finish != FacilityFrameStyle.None &&
                        double.IsFinite(entry.workFactor) && entry.workFactor > 0) return entry;
                throw new ArgumentException("Invalid frame material for " + definition.Id + ": " + item.name);
            }
        }

        internal void Apply(FacilityFeatures features, BuildSpecification build, ContentRelations relations, Vector2Int origin)
        {
            if (!enabled || features.Durability != null || features.CoreCapacity > 0) return;
            (features.Durability, features.Combustion) = Evaluate(features, build, relations, origin, features.Combustion);
        }

        private (FacilityDurabilityDefinition, FacilityCombustionDefinition) Evaluate(FacilityFeatures features,
            BuildSpecification build, ContentRelations relations, Vector2Int origin, FacilityCombustionDefinition combustion)
        {
            if (basic < 1 || storage < 1 || production < 1 || defense < 1 || otherMaterial < 0 || materials == null)
                throw new ArgumentException("Invalid facility durability settings.");
            int points = features.Weapon != null || features.TrapFrame != null ? defense :
                features.Recipes.Count > 0 || features.Role == TransportRole.Processor || features.Kitchen != null ? production :
                features.Role == TransportRole.Storage ? storage : basic;
            int baseCapacity = points;
            var contributions = new List<FacilityDurabilityMaterial>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            CombustionProfileSO combustible = null;
            foreach (var entry in materials)
            {
                string key = relations.Item(entry.item);
                if (!seen.Add(key) || entry.pointsPerUnit < 0)
                    throw new ArgumentException("Invalid or duplicate building material: " + key);
                int units = build.Quantity(key);
                if (units == 0) continue;
                int contribution = checked(units * entry.pointsPerUnit);
                points = checked(points + contribution);
                contributions.Add(new FacilityDurabilityMaterial(key, units, entry.pointsPerUnit, contribution));
                // The first configured combustible material supplies the fire profile for mixed structures.
                if (!combustible && entry.combustion) combustible = entry.combustion;
            }
            foreach (string key in build.Items)
                if (!seen.Contains(key))
                {
                    int units = build.Quantity(key);
                    int contribution = checked(units * otherMaterial);
                    points = checked(points + contribution);
                    contributions.Add(new FacilityDurabilityMaterial(key, units, otherMaterial, contribution));
                }
            bool addFuel = combustion == null && combustible != null;
            if (addFuel)
                combustion = new FacilityCombustionDefinition(
                    combustible.Compile(channel => relations.Channel(channel, 0, 0)),
                    new DungeonStory.World.Spatial.CellCoord(origin.x, origin.y), 0);
            return (new FacilityDurabilityDefinition(points, addFuel, new FacilityDurabilityCalculation(baseCapacity, contributions, points)), combustion);
        }
    }

    [CreateAssetMenu(menuName = "DungeonStory/World/Facility Features/Durability")]
    public sealed class FacilityDurabilitySO : FacilityFeatureSO
    {
        [SerializeField, Min(.001f)] private double capacity = 100;
        [SerializeField, Min(0)] private double fireDamagePerFuel = 1;
        [SerializeField] private ConstructionStageSO[] repairStages = Array.Empty<ConstructionStageSO>();
        [SerializeField, Min(.01f)] private double demolitionSeconds = 1;

        internal override void Apply(FacilityFeatures features, ContentRelations relations)
        {
            features.RequireSingle(this);
            if (repairStages == null) throw new ArgumentException("Missing repair stage list: " + name);
            var repair = repairStages.Length == 0 ? null : new BuildSpecification(Array.ConvertAll(repairStages,
                stage => stage != null ? stage.Compile(relations.Item, relations.Skill) : throw new ArgumentException("Missing repair stage: " + name)));
            features.Durability = new FacilityDurabilityDefinition(capacity, fireDamagePerFuel, repair, demolitionSeconds);
        }
    }
}
