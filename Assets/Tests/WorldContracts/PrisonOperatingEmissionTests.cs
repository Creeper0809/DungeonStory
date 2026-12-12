using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Residents;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class PrisonOperatingEmissionTests
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";

        [TestCase("prison")]
        [TestCase("research")]
        [TestCase("cooking")]
        [TestCase("prison-research")]
        public static void OperatingTimeSurvivesEnvironmentSubsteps(string activity)
        {
            double[] whole = Integrate(new[] { .08 });
            double[] split = Integrate(new[] { .02, .01, .05 });
            for (int i = 0; i < whole.Length; i++)
            {
                Assert.That(whole[i], Is.EqualTo(.08 * 5).Within(1e-6), activity);
                Assert.That(split[i], Is.EqualTo(whole[i]).Within(1e-6), activity);
            }

            double[] Integrate(double[] steps)
            {
                bool prisonWork = activity.StartsWith("prison", StringComparison.Ordinal);
                string source = prisonWork ? "Prison workshop" : activity == "research" ? "Research bench" : "Restaurant kitchen";
                var blueprint = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(Folder + source + ".asset"));
                var heat = AssetDatabase.LoadAssetAtPath<FacilityEmissionSO>(Folder + "OperatingHeat.asset");
                var smoke = Object.Instantiate(heat);
                try
                {
                    using (var edit = new SerializedObject(smoke))
                    {
                        edit.FindProperty("channel").objectReferenceValue = Assets<EnvironmentChannelSO>().Single(c => c.Id == EnvironmentChannels.Smoke);
                        edit.ApplyModifiedPropertiesWithoutUndo();
                    }
                    using (var edit = new SerializedObject(blueprint))
                    {
                        edit.FindProperty("id").stringValue = "contract-operating-substeps";
                        var features = edit.FindProperty("features");
                        int start = features.arraySize;
                        features.arraySize += activity == "prison-research" ? 3 : 2;
                        features.GetArrayElementAtIndex(start).objectReferenceValue = heat;
                        features.GetArrayElementAtIndex(start + 1).objectReferenceValue = smoke;
                        if (activity == "prison-research")
                            features.GetArrayElementAtIndex(start + 2).objectReferenceValue = Assets<FacilityResearchStationSO>().Single();
                        edit.ApplyModifiedPropertiesWithoutUndo();
                    }
                    var simulation = new FacilitySimulation(new Space(), _ => false, (_, _, _) => false);
                    var items = Assets<WorldItemSO>();
                    var tags = Assets<WorldTagSO>();
                    foreach (var item in items)
                    {
                        var value = item.Compile(tags.Contains);
                        Assert.That(simulation.TryRegisterItem(item.Id, value.tags, value.unitMassGrams, value.requiresIdentity), Is.True, item.Id);
                    }
                    var relations = new ContentRelations(simulation.Facilities.AcceptsCountedItem, (_, _, _) => { }, items,
                        Assets<EnvironmentChannelSO>(), Assets<FluidOriginSO>(), Assets<FluidQualitySO>(), Assets<WorldTagSO>(),
                        Assets<MonsterFormSO>(), new(), Assets<CharacterPerformanceSO>(), skill =>
                        {
                            using var edit = new SerializedObject(skill);
                            return edit.FindProperty("id").stringValue;
                        });
                    blueprint.Register(simulation, relations);
                    Assert.That(simulation.Facilities.TryPlaceForSetup("station", blueprint.Id, new CellCoord(1, 0), 0, out var error), Is.True, error);
                    if (prisonWork)
                    {
                        var definition = simulation.Facilities.Definitions.Single(d => d.Id == blueprint.Id);
                        foreach (var input in definition.PrisonWorkInputs)
                            Assert.That(simulation.Facilities.TryDepositItem("station", input.item, input.units), Is.True);
                        Assert.That(simulation.TryGetPrison("station", out var prison), Is.True);
                        double fraction = 0;
                        Assert.That(prison.AdvancePrisonWork(.08, ref fraction, out var worked), Is.Zero);
                        Assert.That(worked, Is.EqualTo(.08).Within(1e-8));
                    }
                    if (activity.Contains("research")) simulation.Facilities.ReportResearchWork("station", .08);
                    if (activity == "cooking") simulation.CreateShopAccess().ReportCookingWork("station", .08);
                    var ambient = new EnvironmentStepInputs(20, 70);
                    Assert.That(simulation.AdvanceOperatingSources(0, ambient).SourceCount, Is.Zero);
                    var total = new double[2];
                    foreach (double step in steps)
                    {
                        var inputs = simulation.AdvanceOperatingSources(step, ambient);
                        Assert.That(inputs.SourceCount, Is.EqualTo(2));
                        for (int i = 0; i < inputs.SourceCount; i++)
                        {
                            var emission = inputs.GetSource(i);
                            int channel = emission.Channel == EnvironmentChannels.Temperature ? 0 : 1;
                            total[channel] += emission.Value * step;
                        }
                    }
                    Assert.That(simulation.AdvanceOperatingSources(.02, ambient).SourceCount, Is.Zero, "All accepted operating time was consumed exactly once.");
                    return total;
                }
                finally
                {
                    Object.DestroyImmediate(smoke);
                    Object.DestroyImmediate(blueprint);
                }
            }
        }

        [Test]
        public static void CaptiveNeedsAdvanceThroughWaitingWorkAndReload()
        {
            var blueprint = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(Folder + "Prison workshop.asset"));
            Object workshop = null;
            try
            {
                using (var data = new SerializedObject(blueprint))
                {
                    data.FindProperty("id").stringValue = "contract-prison-needs";
                    var features = data.FindProperty("features");
                    for (int i = 0; i < features.arraySize; i++)
                    {
                        var entry = features.GetArrayElementAtIndex(i);
                        using var feature = new SerializedObject(entry.objectReferenceValue);
                        if (feature.FindProperty("workPerformance") == null) continue;
                        workshop = Object.Instantiate(entry.objectReferenceValue);
                        using var work = new SerializedObject(workshop);
                        work.FindProperty("workPerformance").objectReferenceValue = null;
                        work.FindProperty("secondaryWorkSkill").objectReferenceValue = null;
                        work.ApplyModifiedPropertiesWithoutUndo();
                        entry.objectReferenceValue = workshop;
                    }
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                Assert.That(workshop, Is.Not.Null);
                var world = ResidentNeedTests.World(routine =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(routine);
                    ResidentNeedTests.ConfigureNeed(routine, ResidentNeedTests.Hunger, 1, .01f, .02f);
                }, catalog =>
                {
                    var list = catalog.FindProperty("facilities");
                    list.arraySize++;
                    list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = blueprint;
                });
                var cell = new CellCoord(5, 0);
                Assert.That(world.Facilities.TryPlaceForSetup("jail", blueprint.Id, cell, 0, out var error), Is.True, error);
                Assert.That(world.Defense.TryEnter("invader:scout", cell, new CellCoord(2, 0)), Is.True);
                string id = world.Defense.ReadInvader(0).CharacterId;
                Assert.That(world.TryCaptureInvader(id, "jail", out error), Is.True, error);
                const double initial = 1;
                var ambient = new EnvironmentStepInputs(20, 70);
                world.Tick(1, ambient);
                Assert.That(ResidentNeedTests.Read(world, id, ResidentNeedTests.Hunger), Is.EqualTo(initial - .01).Within(1e-6));
                var definition = world.Facilities.Definitions.Single(d => d.Id == blueprint.Id);
                foreach (var input in definition.PrisonWorkInputs)
                    Assert.That(world.Facilities.TryDepositItem("jail", input.item, input.units), Is.True);
                world.Tick(.5, ambient);
                Assert.That(ResidentNeedTests.Read(world, id, ResidentNeedTests.Hunger), Is.EqualTo(initial - .025).Within(1e-6));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var restored, out error), Is.True, error);
                world = restored;
                world.Tick(definition.PrisonWorkSeconds + .5, ambient);
                double expected = initial - .01 * (definition.PrisonWorkSeconds + 2) - .02 * definition.PrisonWorkSeconds;
                Assert.That(ResidentNeedTests.Read(world, id, ResidentNeedTests.Hunger), Is.EqualTo(expected).Within(1e-6));
                Assert.That(world.Captivity.Prisoners.Single().CompletedWork, Is.EqualTo(1));
            }
            finally
            {
                if (workshop != null) Object.DestroyImmediate(workshop);
                Object.DestroyImmediate(blueprint);
            }
        }

        [Test]
        public static void LaborEmitsOnlyForAcceptedWorkAndStopsWithoutBacklog()
        {
            var blueprint = Object.Instantiate(AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(Folder + "Prison workshop.asset"));
            var heat = AssetDatabase.LoadAssetAtPath<FacilityEmissionSO>(Folder + "OperatingHeat.asset");
            var smoke = Object.Instantiate(heat);
            try
            {
                using (var data = new SerializedObject(smoke))
                {
                    data.FindProperty("channel").objectReferenceValue = Assets<EnvironmentChannelSO>().Single(c => c.Id == EnvironmentChannels.Smoke);
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(blueprint))
                {
                    var features = data.FindProperty("features");
                    features.arraySize += 2;
                    features.GetArrayElementAtIndex(features.arraySize - 2).objectReferenceValue = heat;
                    features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = smoke;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var simulation = new FacilitySimulation(new Space(), _ => false, (_, _, _) => false);
                var items = Assets<WorldItemSO>();
                var tags = Assets<WorldTagSO>();
                foreach (var item in items)
                {
                    var value = item.Compile(tags.Contains);
                    Assert.That(simulation.TryRegisterItem(item.Id, value.tags, value.unitMassGrams, value.requiresIdentity), Is.True, item.Id);
                }
                var relations = new ContentRelations(simulation.Facilities.AcceptsCountedItem, (_, _, _) => { }, items,
                    Assets<EnvironmentChannelSO>(), new(), new(), new(), Assets<MonsterFormSO>(), new(),
                    Assets<CharacterPerformanceSO>(), skill =>
                    {
                        using var data = new SerializedObject(skill);
                        return data.FindProperty("id").stringValue;
                    });
                blueprint.Register(simulation, relations);
                Assert.That(simulation.Facilities.TryPlaceForSetup("prison", blueprint.Id, new CellCoord(1, 0), 0, out var error), Is.True, error);
                Assert.That(simulation.TryGetPrison("prison", out var prison), Is.True);
                var definition = simulation.Facilities.Definitions.Single(d => d.Id == blueprint.Id);
                var ambient = new EnvironmentStepInputs(20, 70);
                double fraction = 0;
                Assert.That(prison.AdvancePrisonWork(1, ref fraction, out var accepted), Is.Zero);
                Assert.That(accepted, Is.Zero);
                Assert.That(simulation.AdvanceOperatingSources(1, ambient).SourceCount, Is.Zero, "Missing ingredients must not emit.");
                foreach (var input in definition.PrisonWorkInputs)
                    Assert.That(simulation.Facilities.TryDepositItem("prison", input.item, input.units), Is.True);
                double workSeconds = definition.PrisonWorkSeconds;
                Assert.That(prison.AdvancePrisonWork(workSeconds / 2, ref fraction, out accepted), Is.Zero);
                Assert.That(accepted, Is.EqualTo(workSeconds / 2).Within(1e-8));
                AssertSources(simulation.AdvanceOperatingSources(workSeconds, ambient), 2.5f);
                Assert.That(prison.AdvancePrisonWork(workSeconds * 10, ref fraction, out accepted), Is.EqualTo(1));
                Assert.That(accepted, Is.EqualTo(workSeconds / 2).Within(1e-8));
                AssertSources(simulation.AdvanceOperatingSources(workSeconds, ambient), 2.5f);
                Assert.That(simulation.AdvanceOperatingSources(workSeconds, ambient).SourceCount, Is.Zero, "Rejected work cannot leave a delayed emission backlog.");
                Assert.That(prison.AdvancePrisonWork(workSeconds, ref fraction, out _), Is.Zero);
                Assert.That(simulation.AdvanceOperatingSources(workSeconds, ambient).SourceCount, Is.Zero);
                Assert.That(simulation.Facilities.TryGetSnapshot("prison", out var snapshot), Is.True);
                foreach (var output in definition.PrisonWorkOutputs)
                    Assert.That(snapshot.Inventory.Count(output.item), Is.EqualTo(output.units));
            }
            finally
            {
                Object.DestroyImmediate(smoke);
                Object.DestroyImmediate(blueprint);
            }
        }

        private static void AssertSources(EnvironmentStepInputs inputs, float strength)
        {
            Assert.That(inputs.SourceCount, Is.EqualTo(2));
            Assert.That(Enumerable.Range(0, inputs.SourceCount).Select(i => inputs.GetSource(i).Channel),
                Is.EquivalentTo(new[] { EnvironmentChannels.Temperature, EnvironmentChannels.Smoke }));
            for (int i = 0; i < inputs.SourceCount; i++)
            {
                Assert.That(inputs.GetSource(i).Value, Is.EqualTo(strength).Within(.0001));
                Assert.That(inputs.GetSource(i).ProducerId, Is.EqualTo("prison"));
            }
        }

        private static HashSet<T> Assets<T>() where T : Object => AssetDatabase.FindAssets("t:" + typeof(T).Name, new[] { Folder.TrimEnd('/') })
            .Select(guid => AssetDatabase.LoadAssetAtPath<T>(AssetDatabase.GUIDToAssetPath(guid))).ToHashSet();

        private sealed class Space : IFacilityWorld
        {
            private readonly WorldGridSimulation grid = new(4, 1, new CellData(TerrainKind.Ground, CellArea.Interior), ContractFacilityContent.CompileGases());
            public double WorkStepRemainder => 0;
            public double SimulatedWorkSeconds => 0;
            public bool CanIntroduceItem(string item, bool individual) => true;
            public bool HasEnvironmentChannel(string channel) => grid.Environment.TryGetChannel(channel, out _);
            public bool RemoveRegisteredPlacement(string id, out GridChange change, out GridFailure failure) => grid.TryRemove(id, out change, out failure);
            public bool CanPlace(PlacementRequest request, out GridFailure failure, bool allowResourceClearance = false) => grid.Grid.CanPlace(request, out failure);
            public bool TryPlaceFootprint(PlacementRequest request, out GridChange change, out GridFailure failure, bool allowResourceClearance = false) => grid.TryPlace(request, out change, out failure);
            public void Publish(GridChange change) { }
        }
    }
}
