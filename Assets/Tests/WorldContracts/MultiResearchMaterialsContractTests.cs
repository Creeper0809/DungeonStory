using System;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Persistence;
using DungeonStory.World.Research;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class MultiResearchMaterialsContractTests
    {
        private const string Project = "research:two-material-contract";

        [Test]
        public static void ConstructionPickupReservationBlocksSubmissionWithoutConsumingEitherMaterial()
        {
            using var fixture = new Fixture();
            var world = fixture.Create();
            Assert.That(world.Construction.TryAddSupply("first", new CellCoord(10, 0), 32, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("first", "wood", 3), Is.True);
            Assert.That(world.Construction.TryDepositSupply("first", "stone", 2), Is.True);
            Assert.That(world.Construction.TryStart("reserved-bed", "bed", new CellCoord(5, 0), 0, out reason), Is.True, reason);
            var workforce = world.Construction.Workforce;
            Assert.That(workforce.TryAdd("hauler", new CellCoord(1, 0), 4), Is.True);
            Assert.That(workforce.SetExternalDispatch("hauler", true), Is.True);
            Assert.That(workforce.TryAssignSite("hauler", "reserved-bed"), Is.True);
            Assert.That(workforce.TryReadWorker("hauler", out var worker), Is.True);
            Assert.That(worker.Stage, Is.EqualTo(ConstructionWorkerStage.ToSupply));
            Assert.That(worker.Bag.CountedTotal, Is.Zero);
            var stock = world.Construction.SupplySnapshots.Single(row => row.Id == "first").Inventory;
            Assert.That(stock.Count("wood"), Is.EqualTo(3));
            Assert.That(stock.Available("wood"), Is.EqualTo(1));
            Assert.That(world.Research.TryQueue(Project, out reason), Is.False);
            Assert.That(world.Research.Queue, Is.Empty);
            stock = world.Construction.SupplySnapshots.Single(row => row.Id == "first").Inventory;
            Assert.That(stock.Count("wood"), Is.EqualTo(3));
            Assert.That(stock.Available("wood"), Is.EqualTo(1));
            AssertStock(world, "first", "stone", 2);
            Assert.That(world.Construction.TryCancel("reserved-bed", out reason), Is.True, reason);
            AssertStock(world, "first", "wood", 3);
            Assert.That(world.Research.TryQueue(Project, out reason), Is.True, reason);
            AssertStock(world, "first", "wood", 0);
            AssertStock(world, "first", "stone", 0);
        }

        [Test]
        public static void TwoMaterialsAcrossSourcesRejectShortageThenSubmitOnceAcrossJsonAndRequeue()
        {
            using var fixture = new Fixture();
            var world = fixture.Create();
            Assert.That(world.Construction.TryAddSupply("first", new CellCoord(10, 0), 32, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryAddSupply("second", new CellCoord(12, 0), 32, out reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("first", "wood", 1), Is.True);
            Assert.That(world.Construction.TryDepositSupply("second", "wood", 2), Is.True);
            Assert.That(world.Construction.TryDepositSupply("second", "stone", 1), Is.True);
            Assert.That(world.Research.TryQueue(Project, out reason), Is.False);
            Assert.That(reason, Does.Contain(fixture.Stone.DisplayName));
            AssertStock(world, "first", "wood", 1);
            AssertStock(world, "second", "wood", 2);
            AssertStock(world, "second", "stone", 1);
            Assert.That(world.Construction.TryDepositSupply("second", "stone", 1), Is.True);
            Assert.That(world.Research.TryQueue(Project, out reason), Is.True, reason);
            AssertStock(world, "first", "wood", 0);
            AssertStock(world, "second", "wood", 0);
            AssertStock(world, "second", "stone", 0);
            Assert.That(world.Research.TryRemove(Project), Is.True);
            var save = ResidentNeedTests.Save(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out reason), Is.True, reason);
            Assert.That(restored.Research.TryQueue(Project, out reason), Is.True, reason);
            Assert.That(restored.Research.TryRead(Project, out var progress), Is.True);
            Assert.That(progress.MaterialSubmitted, Is.True);
            AssertStock(restored, "first", "wood", 0);
            AssertStock(restored, "second", "stone", 0);
            Assert.That(restored.Research.TryRemove(Project), Is.True);
            Assert.That(restored.Research.TryQueue(Project, out reason), Is.True, reason);
        }

        [TestCase("duplicate")]
        [TestCase("zero")]
        [TestCase("foreign")]
        public static void InvalidSampleAuthoringRejectsWithoutChangingExistingWorld(string invalid)
        {
            using var fixture = new Fixture();
            var world = fixture.Create();
            Assert.That(world.Construction.TryAddSupply("stock", new CellCoord(10, 0), 32, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("stock", "wood", 6), Is.True);
            using var input = new SerializedObject(fixture.ProjectAsset);
            var rows = input.FindProperty("samples");
            if (invalid == "duplicate") rows.GetArrayElementAtIndex(1).FindPropertyRelative("item").objectReferenceValue = fixture.Wood;
            if (invalid == "zero") rows.GetArrayElementAtIndex(1).FindPropertyRelative("units").intValue = 0;
            if (invalid == "foreign") rows.GetArrayElementAtIndex(1).FindPropertyRelative("item").objectReferenceValue = fixture.ForeignWood;
            input.ApplyModifiedPropertiesWithoutUndo();
            Assert.Throws<ArgumentException>(() => fixture.Create());
            AssertStock(world, "stock", "wood", 6);
            Assert.That(world.Research.Queue, Is.Empty);
        }

        [Test]
        public static void EmptyMaterialsAreValidAndDefinitionOwnsItsRequirementList()
        {
            var rows = new[] { new ResearchMaterialRequirement("wood", "Wood", 3), new ResearchMaterialRequirement("stone", "Stone", 2) };
            var definition = Definition(rows);
            rows[0] = default;
            Assert.That(definition.Materials[0].Units, Is.EqualTo(3));
            Assert.That(Definition(Array.Empty<ResearchMaterialRequirement>()).Materials, Is.Empty);
            Assert.Throws<ArgumentException>(() => Definition(new[] { default(ResearchMaterialRequirement) }));
            Assert.Throws<ArgumentException>(() => Definition(new[] { definition.Materials[0], definition.Materials[0] }));
        }

        private static ResearchDefinition Definition(ResearchMaterialRequirement[] rows) => new ResearchDefinition(Project,
            "Two samples", 4, Array.Empty<string>(), Array.Empty<string>(), Array.Empty<ResearchRecipeTarget>(), rows);

        private static void AssertStock(GridWorld world, string source, string item, int units)
        {
            var inventory = world.Construction.SupplySnapshots.Single(row => row.Id == source).Inventory;
            Assert.That(inventory.Count(item), Is.EqualTo(units), source + "/" + item);
            Assert.That(inventory.Available(item), Is.EqualTo(units), source + "/" + item + " reservations");
        }

        public sealed class Fixture : IDisposable
        {
            private readonly WorldContentCatalogSO catalog;
            private readonly ResearchCatalogSO research;
            public readonly ResearchProjectSO ProjectAsset;
            public readonly WorldItemSO Wood, Stone, ForeignWood;
            public Fixture()
            {
                catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
                using var content = new SerializedObject(catalog);
                var items = content.FindProperty("items");
                var definitions = Enumerable.Range(0, items.arraySize).Select(i => (WorldItemSO)items.GetArrayElementAtIndex(i).objectReferenceValue).ToArray();
                Wood = definitions.Single(item => item.Id == "wood");
                Stone = definitions.Single(item => item.Id == "stone");
                ForeignWood = Object.Instantiate(Wood);
                research = Object.Instantiate((ResearchCatalogSO)content.FindProperty("research").objectReferenceValue);
                ProjectAsset = ScriptableObject.CreateInstance<ResearchProjectSO>();
                using (var project = new SerializedObject(ProjectAsset))
                {
                    project.FindProperty("id").stringValue = Project;
                    project.FindProperty("label").stringValue = "기초 자재 연구";
                    var samples = project.FindProperty("samples");
                    samples.arraySize = 2;
                    samples.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = Wood;
                    samples.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 3;
                    samples.GetArrayElementAtIndex(1).FindPropertyRelative("item").objectReferenceValue = Stone;
                    samples.GetArrayElementAtIndex(1).FindPropertyRelative("units").intValue = 2;
                    project.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var researchInput = new SerializedObject(research))
                {
                    var projects = researchInput.FindProperty("projects");
                    int index = projects.arraySize++;
                    projects.GetArrayElementAtIndex(index).objectReferenceValue = ProjectAsset;
                    researchInput.ApplyModifiedPropertiesWithoutUndo();
                }
                content.FindProperty("research").objectReferenceValue = research;
                content.ApplyModifiedPropertiesWithoutUndo();
            }
            public GridWorld Create() => catalog.CreateWorld(20, 4, new CellData(TerrainKind.Ground, CellArea.Interior));
            public void Dispose()
            {
                Object.DestroyImmediate(catalog);
                Object.DestroyImmediate(research);
                Object.DestroyImmediate(ProjectAsset);
                Object.DestroyImmediate(ForeignWood);
            }
        }
    }
}
