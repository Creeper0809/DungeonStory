using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class AuditCoreRulesTests
    {
        public static void Verify()
        {
            InventoryObserverFailureKeepsCommittedTransferAndAllNotifications();
            InvalidEquipmentDoesNotPartiallyEquipTheCharacter();
            RotatedCellAndFractionalAnchorUseTheSameTransform();
            OverlayDefinitionUsesItsAuthoredDisplayRange();
            WorkSettingsExposeTheSameKindsAndRangeAsCommands();
            GeometryQueriesKeepDirectedRoutesAndRejectEnvironmentalPolicies();
            FastAssaultStopsAtAStationaryGuardBetweenSteps();
            WorldPublicContractTests.OversizedUtf8SavePreservesPreviousFile();
        }

        [Test]
        public static void FastAssaultStopsAtAStationaryGuardBetweenSteps()
        {
            var fort = UnityEngine.Object.Instantiate(AssetDatabase.LoadAssetAtPath<FortressSiteSO>(
                "Assets/Settings/World/SandboxContent/East watch fortress.asset"));
            WorldMapGenerationSO map = null;
            try
            {
                using (var data = new SerializedObject(fort))
                {
                    data.FindProperty("soldierStepSeconds").floatValue = .04f;
                    data.FindProperty("guardPosts").arraySize = 0;
                    var entries = data.FindProperty("entrances");
                    for (int i = 0; i < entries.arraySize; i++)
                    {
                        var entry = entries.GetArrayElementAtIndex(i);
                        if (entry.FindPropertyRelative("id").stringValue != ExpeditionContractTests.Lower) continue;
                        var start = entry.FindPropertyRelative("cell").vector2IntValue;
                        entry.FindPropertyRelative("guardCell").vector2IntValue = start + new Vector2Int(3, 0);
                    }
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = ResidentNeedTests.World(cfg => ResidentNeedTests.HoldNeedsAtFraction(cfg), catalog =>
                {
                    map = ResidentNeedTests.BindRegionalFort(catalog, fort);
                    using var settings = new SerializedObject(fort);
                    ResidentNeedTests.UseEntranceGuards(settings, catalog);
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }, regional: true);
                const string person = ResidentNeedTests.Person;
                var ambient = new EnvironmentStepInputs(20, 70);
                Assert.That(world.Campaign.TryDepart(ExpeditionContractTests.Fort, new[] { person }, ExpeditionMode.Direct, out var reason), Is.True, reason);
                for (int i = 0; i < 1200 && world.Campaign.Phase == ExpeditionPhase.Outbound; i++) world.Tick(.1, ambient);
                Assert.That(world.Campaign.TryDeploy(ExpeditionContractTests.Lower, new[] { person }, ExpeditionOrder.Assault, out reason), Is.True, reason);
                var guard = world.Campaign.Guards.Single(g => g.EntryId == ExpeditionContractTests.Lower);
                Assert.That(guard.IsPatrol, Is.False);
                bool multipleSteps = false, met = false;
                for (int i = 0; i < 8 && !met; i++)
                {
                    var before = world.Campaign.Members.Single().Cell;
                    world.Tick(.1, ambient);
                    var now = world.Campaign.Members.Single().Cell;
                    multipleSteps |= now.Y == before.Y && Math.Abs(now.X - before.X) > 1;
                    Assert.That(now.Y, Is.EqualTo(guard.Cell.Y));
                    Assert.That(now.X, Is.LessThanOrEqualTo(guard.Cell.X), "A fast assault must not skip over the guard's cell.");
                    met = now == guard.Cell;
                }
                Assert.That(multipleSteps, Is.True);
                Assert.That(met, Is.True);
                world = ProductionOrderTests.Reload(world);
                world.Tick(.1, ambient);
                Assert.That(world.Campaign.Members.Single().Cell, Is.EqualTo(guard.Cell));
            }
            finally { UnityEngine.Object.DestroyImmediate(fort); if (map) UnityEngine.Object.DestroyImmediate(map); }
        }

        [Test]
        public static void GeometryQueriesKeepDirectedRoutesAndRejectEnvironmentalPolicies()
        {
            var cells = new CellData[5];
            Array.Fill(cells, new CellData(TerrainKind.Ground, CellArea.Interior));
            var edges = new[] { new BoundaryEdit(new BoundaryCoord(2, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)) };
            var stairs = new TraversalLink("test:one-way", new CellCoord(1, 0), new CellCoord(3, 0), TraversalKind.Stairs, 100, false);
            var geometry = WorldGridSimulation.CreateGeometryQueries(5, 1, cells, edges, new[] { stairs });
            var full = new WorldGridSimulation(5, 1, cells, edges, Array.Empty<PlacementRequest>(), ContractFacilityContent.CompileGases());
            Assert.That(full.TryAddTraversalLink(stairs, out _), Is.True);
            var walker = new TraversalPolicy(canOpenDoors: false);
            for (int from = 0; from < 5; from++)
            for (int to = 0; to < 5; to++)
            {
                var start = new CellCoord(from, 0);
                var goal = new CellCoord(to, 0);
                var actual = geometry.Navigation.FindPath(start, goal, walker);
                var expected = full.Navigation.FindPath(start, goal, walker);
                Assert.That(actual.Status, Is.EqualTo(expected.Status));
                Assert.That(actual.Cost, Is.EqualTo(expected.Cost));
            }
            var environmental = new TraversalPolicy(environmentLimits: new[] { new TraversalLimit(EnvironmentChannels.Smoke, 0, 10) });
            Assert.Throws<ArgumentException>(() => geometry.Navigation.FindPath(default, default, environmental));
            Assert.Throws<ArgumentException>(() => geometry.Navigation.CheapestWaypoint(default, default, environmental, Array.Empty<CellCoord>()));
            Assert.Throws<ArgumentException>(() => geometry.Navigation.MinimumRouteCost(default, default, environmental));
            Assert.That(full.Navigation.FindPath(default, default, environmental).Status, Is.EqualTo(PathStatus.Success));
        }

        [Test]
        public static void InventoryObserverFailureKeepsCommittedTransferAndAllNotifications()
        {
            var errors = new List<Exception>();
            var source = new StockInventory(10, reportNotificationError: errors.Add);
            var destination = new StockInventory(10, reportNotificationError: errors.Add);
            Assert.That(source.TryAdd("wood", 3), Is.True);
            var seen = new List<string>();
            source.ContentsChanged += () => throw new InvalidOperationException("controlled observer failure");
            source.ContentsChanged += () => seen.Add("source contents");
            destination.ContentsChanged += () => seen.Add("destination contents");
            source.Changed += () => seen.Add("source changed");
            destination.Changed += () => seen.Add("destination changed");
            Assert.That(source.TryTransferTo(destination, "wood", 2), Is.True);
            Assert.That(source.Count("wood"), Is.EqualTo(1));
            Assert.That(destination.Count("wood"), Is.EqualTo(2));
            Assert.That(seen, Is.EqualTo(new[] { "source contents", "destination contents", "source changed", "destination changed" }));
            Assert.That(errors.Count, Is.EqualTo(1));
            Assert.That(source.TryTransferTo(destination, "wood", 2), Is.False);
            Assert.That(errors.Count, Is.EqualTo(1));
            Assert.That(seen.Count, Is.EqualTo(4));
        }

        [Test]
        public static void InvalidEquipmentDoesNotPartiallyEquipTheCharacter()
        {
            var equipped = new List<string>();
            int received = 0;
            var actors = new ActorPopulation(acceptsEquipment: item => item == "weapon",
                receiveEquipment: (id, items) =>
                {
                    received++;
                    Assert.That(id, Is.EqualTo("guard"));
                    Assert.That(items, Is.EqualTo(new[] { "weapon" }));
                    equipped.AddRange(items);
                    return true;
                }, readEquipment: _ => equipped.AsReadOnly());
            Assert.That(actors.TrySpawn("guard", default, null, out var actor), Is.True);
            Assert.That(actors.ReceiveEquipment("guard", new[] { "weapon", "unknown" }), Is.False);
            Assert.That(actor.EquippedItems.Count, Is.Zero);
            Assert.That(received, Is.Zero);
            Assert.That(actors.ReceiveEquipment("guard", new[] { "weapon", "weapon" }), Is.False);
            Assert.That(actor.EquippedItems.Count, Is.Zero);
            Assert.That(received, Is.Zero);
            Assert.That(actors.ReceiveEquipment("guard", new[] { "weapon" }), Is.True);
            Assert.That(received, Is.EqualTo(1));
            Assert.That(actors.ReceiveEquipment("guard", new[] { "weapon" }), Is.False);
            Assert.That(received, Is.EqualTo(1));
            Assert.That(actor.EquippedItems, Is.EqualTo(new[] { "weapon" }));
        }

        [Test]
        public static void RotatedCellAndFractionalAnchorUseTheSameTransform()
        {
            var shape = new Footprint(new[] { new CellCoord(0, 0), new CellCoord(1, 0), new CellCoord(0, 1),
                new CellCoord(1, 1), new CellCoord(0, 2), new CellCoord(1, 2) }, OccupancyLayer.Structure);
            var layout = new FacilityNetworkLayout("asymmetric", shape, 0, 0, 0, 0, 0, null, 0, 0, 0);
            var origin = new CellCoord(7, 3);
            for (int rotation = 0; rotation < 4; rotation++)
            {
                var occupied = new HashSet<CellCoord>();
                for (int i = 0; i < layout.ShapeAt(rotation).Count; i++) occupied.Add(layout.ShapeAt(rotation).GetOffset(i));
                for (int index = 0; index < shape.Count; index++)
                {
                    var cell = shape.GetOffset(index);
                    var actual = layout.WorldCell(origin, rotation, cell);
                    var anchor = layout.WorldPoint(origin, rotation, cell.X, cell.Y);
                    Assert.That(anchor, Is.EqualTo(((double)actual.X, (double)actual.Y)));
                    Assert.That(occupied.Contains(new CellCoord(actual.X - origin.X, actual.Y - origin.Y)), Is.True);
                }
                var fractional = layout.WorldPoint(origin, rotation, .25, .75);
                Assert.That(double.IsFinite(fractional.x) && double.IsFinite(fractional.y), Is.True);
            }
        }

        [Test]
        public static void OverlayDefinitionUsesItsAuthoredDisplayRange()
        {
            var humidity = new EnvironmentChannelDefinition("test:humidity", "습도", "", 0, 1,
                overlayColor: new Color32(80, 160, 220, 255));
            Assert.That(humidity.OverlayMinimum, Is.Zero);
            Assert.That(humidity.OverlayMaximum, Is.EqualTo(1));
            Assert.That(humidity.OverlayThreshold, Is.LessThan(.01));
            Assert.Throws<ArgumentException>(() => new EnvironmentChannelDefinition("test:bad", "bad", "", 0, 1,
                overlayColor: new Color32(), overlayMaximum: 0));
        }

        [Test]
        public static void WorkSettingsExposeTheSameKindsAndRangeAsCommands()
        {
            var world = ResidentNeedTests.World(_ => { });
            foreach (string kind in ResidentWorkKinds.Supported)
            {
                Assert.That(world.Residents.TrySetWorkPriority(ResidentNeedTests.Person, kind, ResidentWorkKinds.MaximumPriority), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(ResidentNeedTests.Person, kind, ResidentWorkKinds.MaximumPriority + 1), Is.False);
                Assert.That(world.Residents.WorkPriority(ResidentNeedTests.Person, kind), Is.EqualTo(ResidentWorkKinds.MaximumPriority));
            }
            world = ProductionOrderTests.Reload(world);
            foreach (string kind in ResidentWorkKinds.Supported)
                Assert.That(world.Residents.WorkPriority(ResidentNeedTests.Person, kind), Is.EqualTo(ResidentWorkKinds.MaximumPriority));
        }
    }
}
