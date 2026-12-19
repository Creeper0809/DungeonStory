using System;
using System.Linq;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Inventory;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class RaidOriginSupplyContractTests
    {
        public static void Run()
        {
            AvailabilityReadsTheSameFiniteDepotAndExcludesPreparedTransfers();
            ReloadKeepsConsumedStockInsteadOfReissuingInitialSupplies();
            MissingSiteItemAndDepotDoNotInventUsableSupplies();
        }

        [Test]
        public static void AvailabilityReadsTheSameFiniteDepotAndExcludesPreparedTransfers()
        {
            var fixture = new Fixture();
            var supply = fixture.Simulation.RaidSupply;
            Assert.That(supply.Available(Fixture.Origin, "wood"), Is.EqualTo(8));
            Assert.That(supply.Available(Fixture.Origin, "wood"), Is.EqualTo(8));
            Assert.That(fixture.Equipment.Created, Is.EqualTo(1));
            var first = new StockInventory(8);
            var second = new StockInventory(8);
            Assert.That(supply.TryPrepare(Fixture.Origin, "first-raid", new[] { new StockTransferTarget(first.Transfers, "wood", 5) }, out var batch, out var reason), Is.True, reason);
            using (batch)
            {
                Assert.That(supply.Available(Fixture.Origin, "wood"), Is.EqualTo(3));
                Assert.That(fixture.Equipment.Depot.Inventory.Count("wood"), Is.EqualTo(8), "Preparing a departure reserves the original stock without consuming it.");
                Assert.That(supply.TryPrepare(Fixture.Origin, "second-raid", new[] { new StockTransferTarget(second.Transfers, "wood", 4) }, out var refused, out _), Is.False);
                Assert.That(refused, Is.Null);
                Assert.That(supply.Available(Fixture.Origin, "wood"), Is.EqualTo(3));
                Assert.That(first.Count("wood"), Is.Zero);
                Assert.That(second.Count("wood"), Is.Zero);
            }
            Assert.That(supply.Available(Fixture.Origin, "wood"), Is.EqualTo(8));
            Assert.That(supply.TryPrepare(Fixture.Origin, "accepted-raid", new[] { new StockTransferTarget(first.Transfers, "wood", 3) }, out batch, out reason), Is.True, reason);
            using (batch) Assert.That(batch.TryCommit(() => true), Is.True);
            Assert.That(supply.Available(Fixture.Origin, "wood"), Is.EqualTo(5));
            Assert.That(first.Count("wood"), Is.EqualTo(3));
            Assert.That(fixture.Equipment.Created, Is.EqualTo(1));
        }

        [Test]
        public static void ReloadKeepsConsumedStockInsteadOfReissuingInitialSupplies()
        {
            var fixture = new Fixture();
            var bag = new StockInventory(8);
            Assert.That(fixture.Simulation.RaidSupply.TryPrepare(Fixture.Origin, "depart", new[] { new StockTransferTarget(bag.Transfers, "wood", 3) }, out var batch, out var reason), Is.True, reason);
            using (batch) Assert.That(batch.TryCommit(() => true), Is.True);
            var saved = JsonUtility.FromJson<ExpeditionCheckpoint>(JsonUtility.ToJson(fixture.Simulation.Capture()));
            var restored = new Fixture();
            restored.Simulation.Restore(saved, WorldCheckpoint.CurrentVersion);
            Assert.That(restored.Simulation.RaidSupply.Available(Fixture.Origin, "wood"), Is.EqualTo(5));
            Assert.That(restored.Simulation.RaidSupply.Available(Fixture.Origin, "wood"), Is.EqualTo(5));
            Assert.That(restored.Equipment.Created, Is.EqualTo(1));
            Assert.That(fixture.Simulation.RaidSupply.Available(Fixture.Origin, "wood"), Is.EqualTo(5));
            Assert.That(bag.Count("wood"), Is.EqualTo(3));
        }

        [Test]
        public static void MissingSiteItemAndDepotDoNotInventUsableSupplies()
        {
            var fixture = new Fixture();
            Assert.That(fixture.Simulation.RaidSupply.Available("unplaced-origin", "wood"), Is.Zero);
            Assert.That(fixture.Equipment.Created, Is.Zero);
            Assert.That(fixture.Simulation.RaidSupply.Available(Fixture.Origin, "missing-item"), Is.Zero);
            Assert.That(fixture.Simulation.RaidSupply.Available(Fixture.Origin, "wood"), Is.EqualTo(8));
            var withoutDepot = new Fixture(withEconomy: false);
            Assert.That(withoutDepot.Simulation.RaidSupply.AvailableRations(Fixture.Origin), Is.EqualTo(5));
            Assert.That(withoutDepot.Simulation.RaidSupply.AvailableRations("unplaced-origin"), Is.Zero);
            Assert.That(withoutDepot.Simulation.RaidSupply.Available(Fixture.Origin, "ration"), Is.Zero,
                "The separate guard pantry is not the raid-supply depot.");
            Assert.That(withoutDepot.Simulation.RaidSupply.Available(Fixture.Origin, "wood"), Is.Zero);
            Assert.That(withoutDepot.Equipment.Created, Is.Zero);
        }

        private sealed class Fixture
        {
            internal const string Origin = "fort:supply-query";
            internal readonly Equipment Equipment = new();
            internal readonly ExpeditionSimulation Simulation;
            internal Fixture(bool withEconomy = true)
            {
                var entry = new FortEntrance("open", "Open", new CellCoord(0, 0), new CellCoord(0, 0), false, false, 0, 1, 0);
                var layout = new FortLayout(10, 3,
                    Enumerable.Range(0, 10).Select(x => new CellCoord(x, 0)).ToArray(), Array.Empty<BoundaryCoord>(), Array.Empty<TraversalLink>(),
                    Array.Empty<CellCoord>(), new CellCoord(2, 0), new CellCoord(3, 0), new CellCoord(1, 0), new CellCoord(8, 0),
                    new CellCoord(0, 0), new CellCoord(1, 0), 1, .1, .1, .1, new[] { entry },
                    shell: Enumerable.Repeat(CellArea.Interior, 30).ToArray(), gates: Array.Empty<FortGate>(), usesLegacyPatrol: false);
                var economy = withEconomy ? new FortEconomyDefinition(32, Array.Empty<FortProductionDefinition>(), new[] { new InventoryStack("wood", 8) }) : null;
                var fort = new FortDefinition(Origin, "Supply query", .5, .5, .1, .2, 100, layout, new CellCoord(8, 0), "ration", 5, economy: economy);
                var region = HexWorld.Generate(new HexWorldDefinition(2, 2, 1, "road", new[] { new HexTerrain("road", "Road", 1, 1, true, 0xbda780) },
                    new[] { new HexSiteRule(Origin, "Supply query", 1, 2, true) }), 61429);
                Simulation = new ExpeditionSimulation(new Roster(), () => true, new Guards(), trainingEquipment: Equipment);
                Simulation.Configure(new[] { fort }, region, new TravelPartyDefinition("expedition", "Expedition", "player", new TravelProfile("walking", 1), true));
            }
        }
        private sealed class Equipment : IFortRecruitmentEquipment
        {
            internal StockExchange Depot;
            internal int Created;
            public StockExchange CreateDepot(string site, FortDefinition definition, bool restoring, InventoryStack[] stock = null, SavedStockLot[] food = null)
            {
                Assert.That(Depot, Is.Null, "A query must reuse the existing depot.");
                Created++;
                return Depot = new StockExchange(definition.Economy.Capacity, _ => true, _ => false,
                    stock ?? Array.Empty<InventoryStack>(), food: food);
            }
            public int Available(string site, string weapon) => Depot?.Inventory.Available(weapon) ?? 0;
            public bool TryReserve(string site, string weapon, string actor, string owner, string savedInstance,
                out IFortRecruitmentKit kit, int equipmentCapacity = 8, string species = null) => throw new InvalidOperationException("No recruitment is configured.");
        }
        private sealed class Roster : IExpeditionRoster
        {
            public double Walking(string id) => 1;
            public void AdvanceNeeds(string id, double seconds, bool working) { }
            public bool CanLeave(string id) => false;
            public bool TryLeave(string id) => false;
            public bool TryRestoreAway(string id) => false;
            public void Return(string id) => throw new InvalidOperationException("No expedition is configured.");
            public bool TryHit(string id, uint seed, double fraction) => false;
            public bool TryReadCondition(string id, out bool down, out bool wounded) { down = wounded = false; return false; }
            public void Record(string id, string detail, (string site, CellCoord cell)? field) { }
        }
        private sealed class Guards : IExpeditionGuards
        {
            public void Bind(string id, string fort, string entry, bool expectExisting, string species = null) => throw new InvalidOperationException("This origin has no guards.");
            public string SelectAtPost(string id, double seconds, string food, bool foodAvailable, bool bedAvailable, bool working, out string servingActivity) => throw new InvalidOperationException();
            public string BeginRest(string id) => throw new InvalidOperationException();
            public bool AdvanceRest(string id, string activity, double seconds, ref double elapsed, out bool completed) => throw new InvalidOperationException();
            public bool TryRead(string id, out ExpeditionGuardCondition state) { state = default; return false; }
            public bool TryHit(string id, uint seed, double fraction) => false;
            public bool TryEat(string id, string item, string activity, string fort, CellCoord cell) => false;
            public bool CanCapture(string id, string prison, string escort) => false;
            public bool TryCapture(string id, string fort, string escort, CellCoord cell, string prison, out string reason) { reason = "No guards."; return false; }
            public bool ReturnCaptured(string id, Predicate<string> returningEscort) => false;
            public void RestoreLegacyReadiness(string id, double remainingFraction) => throw new InvalidOperationException();
        }
    }
}
