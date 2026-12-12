using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class GateAndPlunderCompositionTests
    {
        private static void Until(GridWorld world, Func<bool> condition)
        {
            for (int i = 0; i < 1000 && !condition(); i++) world.Tick(.1, new EnvironmentStepInputs(20, 70));
            Assert.That(condition(), Is.True, "Expected campaign or raid transition.");
        }

        [Test]
        public static void SecondWarehouseFillsTheRemainingBagAfterReload()
        {
            WarehousePlunderObjectiveSO objective = null;
            try
            {
                var world = ResidentNeedTests.World(_ => {}, catalog =>
                {
                    var objectives = catalog.FindProperty("raidObjectives");
                    for (int i = 0; i < objectives.arraySize; i++)
                    {
                        var row = objectives.GetArrayElementAtIndex(i);
                        if (row.objectReferenceValue is not WarehousePlunderObjectiveSO source || source.Id != "warehouse-raid") continue;
                        objective = Object.Instantiate(source);
                        using var edit = new SerializedObject(objective);
                        edit.FindProperty("visitMoreTargets").boolValue = true;
                        edit.ApplyModifiedPropertiesWithoutUndo();
                        row.objectReferenceValue = objective;
                    }
                });
                Assert.That(objective, Is.Not.Null);
                foreach (var pair in new[] { ("first", 7, 1), ("second", 3, 5) })
                {
                    Assert.That(world.Facilities.TryPlaceForSetup(pair.Item1, "warehouse", new CellCoord(pair.Item2, 0), 0, out var error), Is.True, error);
                    Assert.That(world.Facilities.TryDepositItem(pair.Item1, "wood", pair.Item3), Is.True);
                }
                Assert.That(world.Defense.TryAnnounceRaid("warehouse-raid", "first", out var notice), Is.True);
                Assert.That(world.Defense.TrySendRaider(notice, "invader:scout", new CellCoord(5, 0)), Is.True);
                Until(world, () => world.Defense.LootTaken == 1);
                world = ProductionOrderTests.Reload(world);
                Assert.That(world.Defense.ReadInvader(0).CargoUnits, Is.EqualTo(1));
                Until(world, () => world.Defense.ActiveCount == 0);
                Assert.That(world.Defense.LootTaken, Is.EqualTo(2));
                Assert.That(world.Defense.LootEscaped, Is.EqualTo(2));
                Assert.That(world.Facilities.TryGetSnapshot("second", out var second), Is.True);
                Assert.That(second.Inventory.Count("wood"), Is.EqualTo(4));
            }
            finally { if (objective) Object.DestroyImmediate(objective); }
        }

        [Test]
        public static void TwoGateSitesRestoreOnlyTheWorkedGateAndItsEntrance()
        {
            var west = Gate("west", 2, 3, 1);
            var east = Gate("east", 8, 7, 9);
            FortressSiteSO site = null;
            WorldMapGenerationSO map = null;
            try
            {
                var world = ResidentNeedTests.World(_ => {}, catalog =>
                {
                    site = ResidentNeedTests.CloneRegionalFort(catalog, ExpeditionContractTests.Fort, out map);
                    using var edit = new SerializedObject(site);
                    foreach (var name in new[] { "volumes", "walls", "stairs", "cover", "decorations", "previousPositions", "guardPosts", "recruitmentProfiles", "supplyRoutes", "containers" })
                        edit.FindProperty(name).arraySize = 0;
                    foreach (var name in new[] { "garrisonProfile", "recruitmentProfile", "economyProfile" })
                        edit.FindProperty(name).objectReferenceValue = null;
                    edit.FindProperty("dimensions").vector2IntValue = new Vector2Int(11, 3);
                    var volumes = edit.FindProperty("volumes"); volumes.arraySize = 1;
                    var volume = volumes.GetArrayElementAtIndex(0);
                    volume.FindPropertyRelative("origin").vector2IntValue = Vector2Int.zero;
                    volume.FindPropertyRelative("size").vector2IntValue = new Vector2Int(11, 3);
                    volume.FindPropertyRelative("area").enumValueIndex = (int)CellArea.Interior;
                    edit.FindProperty("objective").vector2IntValue = At(5);
                    edit.FindProperty("patrolStart").vector2IntValue = At(0);
                    edit.FindProperty("patrolEnd").vector2IntValue = At(1);
                    edit.FindProperty("diningCell").vector2IntValue = At(1);
                    var floors = edit.FindProperty("floors"); floors.arraySize = 1;
                    var floor = floors.GetArrayElementAtIndex(0);
                    floor.FindPropertyRelative("firstX").intValue = 0;
                    floor.FindPropertyRelative("lastX").intValue = 10;
                    floor.FindPropertyRelative("y").intValue = 0;
                    var gates = edit.FindProperty("gates"); gates.arraySize = 2;
                    gates.GetArrayElementAtIndex(0).objectReferenceValue = west;
                    gates.GetArrayElementAtIndex(1).objectReferenceValue = east;
                    var entries = edit.FindProperty("entrances"); entries.arraySize = 4;
                    for (int i = 0; i < 4; i++)
                    {
                        var entry = entries.GetArrayElementAtIndex(i);
                        string id = new[] { "west-lever", "east-lever", "west-breach", "east-breach" }[i];
                        entry.FindPropertyRelative("id").stringValue = id;
                        entry.FindPropertyRelative("label").stringValue = id;
                        entry.FindPropertyRelative("requiresGate").boolValue = i >= 2;
                        entry.FindPropertyRelative("targetsGate").boolValue = i < 2;
                        entry.FindPropertyRelative("gate").objectReferenceValue = i % 2 == 0 ? west : east;
                        entry.FindPropertyRelative("cell").vector2IntValue = At(i % 2 == 0 ? 0 : 10);
                        entry.FindPropertyRelative("guardStrength").floatValue = 0;
                        entry.FindPropertyRelative("strikeInterval").floatValue = 1;
                    }
                    edit.ApplyModifiedPropertiesWithoutUndo();
                }, regional: true);
                const string reserve = "test:reserve";
                Assert.That(world.Construction.Workforce.TryAdd(reserve, new CellCoord(2, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(reserve), Is.True);
                var fort = world.Campaign.Forts.Single(value => value.Id == site.Id);
                Assert.That(world.TryReadActorCell(ResidentNeedTests.Person, out var homeCell), Is.True);
                Assert.That(world.Campaign.TryDepart(fort.Id, new[] { ResidentNeedTests.Person, reserve }, ExpeditionMode.Direct, out var reason), Is.True, reason);
                Until(world, () => world.Campaign.Phase == ExpeditionPhase.Siege);
                Assert.That(world.Campaign.TryDeploy("west-lever", new[] { ResidentNeedTests.Person }, ExpeditionOrder.OpenGateQuietly, out reason), Is.True, reason);
                var gate = fort.Layout.Gates[0];
                Until(world, () => world.Campaign.ReadGateProgress(gate) > 0);
                double partial = world.Campaign.ReadGateProgress(gate);
                Assert.That(partial, Is.LessThan(1));
                world = ProductionOrderTests.Reload(world);
                fort = world.Campaign.Forts.Single(value => value.Id == site.Id);
                Assert.That(world.Campaign.ReadGateProgress(fort.Layout.Gates[0]), Is.EqualTo(partial).Within(.000001));
                Until(world, () => world.Campaign.ReadGateProgress(fort.Layout.Gates[0]) == 1);
                world = ProductionOrderTests.Reload(world);
                fort = world.Campaign.Forts.Single(value => value.Id == site.Id);
                Assert.That(world.Campaign.BattlefieldGrid.GetBoundary(fort.Layout.Gates[0].Edge).Kind, Is.EqualTo(BoundaryKind.OpenDoor));
                Assert.That(world.Campaign.BattlefieldGrid.GetBoundary(fort.Layout.Gates[1].Edge).Kind, Is.EqualTo(BoundaryKind.ClosedDoor));
                Assert.That(world.Campaign.TryDeploy("east-breach", new[] { reserve }, out _), Is.False);
                Assert.That(world.Campaign.TryDeploy("west-breach", new[] { reserve }, out reason), Is.True, reason);
                Assert.That(world.Campaign.TryWithdraw(out reason), Is.True, reason);
                Until(world, () => world.Campaign.Phase == ExpeditionPhase.Home);
                var entries = ResidentNeedTests.Save(world).residents.facts.Where(f =>
                    f.kind == "journal:expedition" && f.subject == ResidentNeedTests.Person).OrderBy(f => f.id).ToArray();
                Assert.That(entries.Length, Is.EqualTo(3));
                Assert.That(entries[0].site, Is.Null.Or.Empty);
                Assert.That(new CellCoord(entries[0].x, entries[0].y), Is.EqualTo(homeCell));
                Assert.That(entries[1].site, Is.EqualTo(fort.Id));
                Assert.That(new CellCoord(entries[1].x, entries[1].y), Is.EqualTo(fort.Layout.Gates[0].Lever));
                Assert.That(entries[2].site, Is.Null.Or.Empty);
                Assert.That(world.TryReadActorCell(ResidentNeedTests.Person, out var returnCell), Is.True);
                Assert.That(new CellCoord(entries[2].x, entries[2].y), Is.EqualTo(returnCell));
            }
            finally
            {
                if (site) Object.DestroyImmediate(site);
                if (map) Object.DestroyImmediate(map);
                Object.DestroyImmediate(west);
                Object.DestroyImmediate(east);
            }
        }

        private static Vector2Int At(int x) => new Vector2Int(x, 0);
        private static FortGateSO Gate(string id, int outside, int inside, int lever)
        {
            var gate = ScriptableObject.CreateInstance<FortGateSO>();
            using var edit = new SerializedObject(gate);
            edit.FindProperty("id").stringValue = id;
            edit.FindProperty("outside").vector2IntValue = At(outside);
            edit.FindProperty("inside").vector2IntValue = At(inside);
            edit.FindProperty("lever").vector2IntValue = At(lever);
            edit.ApplyModifiedPropertiesWithoutUndo();
            return gate;
        }
    }
}
