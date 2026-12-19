using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Persistence;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.TerrainGeneration;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ResourceGenerationContractTests
    {
        private readonly List<Object> temporary = new();
        private T Clone<T>(T source) where T : Object
        { Assert.That(source, Is.Not.Null); var copy = Object.Instantiate(source); temporary.Add(copy); return copy; }
        private static void Edit(Object target, Action<SerializedObject> change)
        { using var data = new SerializedObject(target); change(data); data.ApplyModifiedPropertiesWithoutUndo(); }
        private LocalTerrainProfileSO Profile() => Clone(AssetDatabase.LoadAssetAtPath<LocalTerrainProfileSO>(
            "Assets/Settings/World/Demo/NaturalTerrain/Local terrain.asset"));
        private static WorldContentCatalogSO Catalog => AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
        private static WorldItemSO Item(string id)
        {
            using var data = new SerializedObject(Catalog); var items = data.FindProperty("items");
            for (int i = 0; i < items.arraySize; i++)
                if (items.GetArrayElementAtIndex(i).objectReferenceValue is WorldItemSO item && item.Id == id) return item;
            throw new AssertionException("Missing authored test item: " + id);
        }
        private static void Rules(LocalTerrainProfileSO profile, params (string key, ResourceSiteDefinitionSO definition)[] values) => Edit(profile, data =>
        {
            data.FindProperty("surface").intValue = 24;
            data.FindProperty("guaranteeStartingLandmarks").boolValue = false;
            data.FindProperty("caveFrequency").enumValueIndex = 0;
            var rules = data.FindProperty("resourceRules"); rules.arraySize = values.Length;
            for (int i = 0; i < rules.arraySize; i++)
            {
                var row = rules.GetArrayElementAtIndex(i);
                row.FindPropertyRelative("key").stringValue = values[i].key;
                row.FindPropertyRelative("label").stringValue = "자원 " + (i + 1);
                row.FindPropertyRelative("definition").objectReferenceValue = values[i].definition;
                row.FindPropertyRelative("frequency").enumValueIndex = (int)GenerationFrequency.Frequent;
                row.FindPropertyRelative("minimumY").intValue = 1;
                row.FindPropertyRelative("surfaceClearance").intValue = 1;
                row.FindPropertyRelative("edgeMargin").intValue = 1;
                row.FindPropertyRelative("excludeStartColumns").boolValue = false;
                row.FindPropertyRelative("preferExposedCaveFloor").boolValue = false;
                row.FindPropertyRelative("startingPlacement").enumValueIndex = (int)StartingResourcePlacement.None;
                row.FindPropertyRelative("patchWidth").intValue = 12;
                row.FindPropertyRelative("patchHeight").intValue = 10;
                row.FindPropertyRelative("minimumSpacing").intValue = 2;
            }
        });
        private static GridWorld Create(LocalTerrainProfileSO profile, out LocalTerrainResult generated) =>
            new LocalWorldFactory(Catalog, profile, Array.Empty<BuilderProfileSO>(), Array.Empty<DungeonStory.World.LocalCellRegion>(),
                Array.Empty<DungeonStory.World.LocalOutdoorGas>(), "Resource generation contract").CreateForStart(
                128, 48, new CellData(TerrainKind.Ground, CellArea.Exterior), 17, default,
                new TerrainStartFootprint(0, 0, 3, 2, CellArea.Exterior, true, 4), out generated, out _);
        private ResourceSiteDefinitionSO Resource(LocalTerrainProfileSO profile, int index)
        { using var data = new SerializedObject(profile); return (ResourceSiteDefinitionSO)data.FindProperty("resourceRules").GetArrayElementAtIndex(index).FindPropertyRelative("definition").objectReferenceValue; }
        [TearDown] public void Cleanup()
        { for (int i = temporary.Count - 1; i >= 0; i--) Object.DestroyImmediate(temporary[i]); temporary.Clear(); }

        [Test]
        public void ArbitraryRulesAndSharedDefinitionsHaveStableDistinctInstanceKeys()
        {
            var rules = new[]
            {
                new ResourceSiteGenerationRule("a/b", "mineral", GenerationFrequency.Normal, exactCount: 2),
                new ResourceSiteGenerationRule("a", "mineral", GenerationFrequency.Normal, exactCount: 2),
                new ResourceSiteGenerationRule("third", "crystal", GenerationFrequency.Normal, exactCount: 2)
            };
            var profile = new LocalTerrainProfile(12, 0, 4, 2, 1000, rules, 0);
            var start = new TerrainStartFootprint(0, 0, 3, 2);
            var first = LocalTerrainGenerator.Generate(7, "home", 80, 20, profile, start);
            var second = LocalTerrainGenerator.Generate(7, "home", 80, 20, profile, start);
            Assert.That(first.Sites.Count, Is.EqualTo(6));
            Assert.That(first.Sites.Select(site => site.InstanceKey).Distinct().Count(), Is.EqualTo(6));
            Assert.That(first.Sites.Select(site => (site.InstanceKey, site.DefinitionKey, site.Cell)),
                Is.EqualTo(second.Sites.Select(site => (site.InstanceKey, site.DefinitionKey, site.Cell))));
            foreach (var rule in rules) Assert.That(first.Sites.Count(site => site.RuleKey == rule.Key && site.DefinitionKey == rule.DefinitionId), Is.EqualTo(2));
        }

        [Test]
        public void NoResourceRulesStillCreateLakesAndRoundTripTheirFiniteWater()
        {
            var profile = Profile(); Rules(profile);
            var world = Create(profile, out var generated);
            Assert.That(profile.ResourceOptions, Is.Empty); Assert.That(generated.Sites, Is.Empty);
            Assert.That(generated.Lakes, Is.Not.Empty); Assert.That(world.NaturalResourceSites, Is.Empty);
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            Assert.That(restored.NaturalResourceSites, Is.Empty);
            Assert.That(restored.Liquids.OccupiedCells.Select(cell => (cell, restored.Liquids.UnitsAt(cell))),
                Is.EquivalentTo(world.Liquids.OccupiedCells.Select(cell => (cell, world.Liquids.UnitsAt(cell)))));
        }

        [Test]
        public void FourAuthoredRulesCompileThreeTypedDefinitionsAndKeepSitesAcrossReload()
        {
            var profile = Profile(); var source = Resource(profile, 0); var ore = Resource(profile, 1); var stone = Clone(ore);
            Edit(stone, data => { data.FindProperty("id").stringValue = "resource:stone"; data.FindProperty("resource").objectReferenceValue = Item("stone"); });
            Rules(profile, ("ore-west", ore), ("ore-east", ore), ("well", source), ("stone", stone));
            var world = Create(profile, out var generated);
            Assert.That(profile.ResourceOptions.Count, Is.EqualTo(4));
            foreach (var option in profile.ResourceOptions) Assert.That(generated.Sites.Any(site => site.RuleKey == option.Key), Is.True, option.Key);
            Assert.That(world.NaturalResourceSites.Select(site => site.ResourceKind).Distinct().Count(), Is.EqualTo(3));
            var before = world.NaturalResourceSites.Select(site => (site.Id, site.DefinitionId, site.Cell)).ToArray();
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(saved.naturalEnvironment.resources.definitions.Length, Is.EqualTo(3), "Shared definition is registered once.");
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            Assert.That(restored.NaturalResourceSites.Select(site => (site.Id, site.DefinitionId, site.Cell)), Is.EquivalentTo(before));
            var unregistered = Clone(Item("stone"));
            Edit(stone, data => data.FindProperty("resource").objectReferenceValue = unregistered);
            Assert.Throws<ArgumentException>(() => Create(profile, out _));
            Assert.That(world.NaturalResourceSites.Select(site => (site.Id, site.DefinitionId, site.Cell)), Is.EquivalentTo(before));
        }

        [Test]
        public void DuplicateRulesUnknownFrequencyKeysAndConflictingDefinitionsReject()
        {
            var rule = new ResourceSiteGenerationRule("one", "mineral", GenerationFrequency.Normal);
            Assert.Throws<ArgumentException>(() => new LocalTerrainProfile(12, 0, 4, 2, 1000, new[] { rule, rule }, 0));
            var frequency = new ResourceSiteFrequency("one", GenerationFrequency.None);
            Assert.Throws<ArgumentException>(() => new LocalGenerationSettings(0, 0, 0, 0, 0, 0, 0, resources: new[] { frequency, frequency }));
            var unknown = new LocalGenerationSettings(0, 0, 0, 0, 0, 0, 0, resources: new[] { new ResourceSiteFrequency("missing", GenerationFrequency.None) });
            Assert.Throws<ArgumentException>(() => new LocalTerrainProfile(12, 0, 4, 2, 1000, new[] { rule }, 0, distribution: unknown));
            var profile = Profile(); var ore = Resource(profile, 1); var duplicate = Clone(ore);
            Rules(profile, ("one", ore), ("two", duplicate));
            Assert.Throws<ArgumentException>(() => profile.Compile());
        }
    }
}
