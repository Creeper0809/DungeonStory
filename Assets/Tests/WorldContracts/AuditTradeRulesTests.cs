using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Industry;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using DungeonStory.World.Trade;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class AuditTradeRulesTests
    {
        private const string Store = "audit-trade-stock", Porter = "audit-porter", Ingot = "ingot", Ore = "ore", Visitor = "audit-caravan";
        private static CellCoord At(int x) => new(x, 0);

        public static void Verify()
        {
            FourUnitHandoffSettlesBeforeThrowingObserversAndCanSaveImmediately();
            GeneralShipmentsPreserveCargoWhenRequiredSettlementRejects();
            QuoteAndCommandShareUnloadMoneyAndRestoredPendingLimits();
            CapturedLoadsStayWithTheirOrdersAcrossRestoreAndCancellation();
        }

        [Test]
        public static void FourUnitHandoffSettlesBeforeThrowingObserversAndCanSaveImmediately()
        {
            var fixture = new Fixture();
            Assert.That(fixture.Market.TrySell(Ingot, 10, Store, out var error), Is.True, error);
            Snapshot saved = null;
            int delivered = 0, recorded = 0;
            fixture.Crew.Shipments.Delivered += (_, _) => throw new InvalidOperationException("Expected delivery observer failure.");
            fixture.Crew.Shipments.Delivered += (_, units) =>
            {
                delivered += units;
                Assert.That(fixture.Market.Balance, Is.EqualTo(28));
                Assert.That(fixture.Market.Pending(Ingot), Is.EqualTo(6));
                Assert.That(fixture.Worker(Porter).Stage, Is.Not.EqualTo(ConstructionWorkerStage.ToSite));
                saved = fixture.Capture();
            };
            fixture.Crew.Shipments.HandedOver += (_, _, _, _) => throw new InvalidOperationException("Expected handover observer failure.");
            fixture.Crew.Shipments.HandedOver += (_, _, _, units) => recorded += units;
            using var errors = new StringWriter();
            var priorErrors = Console.Error;
            try
            {
                Console.SetError(errors);
                fixture.Until(() => saved != null);
            }
            finally { Console.SetError(priorErrors); }
            Assert.That(errors.ToString(), Does.Contain("Expected delivery observer failure").And.Contain("Expected handover observer failure"));
            Assert.That(delivered, Is.EqualTo(4));
            Assert.That(recorded, Is.EqualTo(4), "A failed earlier observer cannot suppress later handover observers.");
            var restored = Fixture.Restore(saved);
            Assert.That(restored.Market.Balance, Is.EqualTo(28));
            Assert.That(restored.Market.Pending(Ingot), Is.EqualTo(6));
            Assert.That(restored.Market.TryDepart(out error), Is.True, error);
            Assert.That(restored.Owned(Ingot), Is.EqualTo(6));
            restored = Fixture.Restore(restored.Capture());
            for (int i = 0; i < 20; i++) restored.Crew.Advance(.1);
            Assert.That(restored.Market.Balance, Is.EqualTo(28));
            Assert.That(restored.Owned(Ingot), Is.EqualTo(6));
            Assert.That(restored.Market.Pending(Ingot), Is.Zero);
        }

        [Test]
        public static void GeneralShipmentsPreserveCargoWhenRequiredSettlementRejects()
        {
            var fixture = new Fixture();
            Assert.That(fixture.Crew.Shipments.TryOpen("plain-shipment", Store, Ingot, 4, At(0)), Is.True);
            fixture.Until(() => fixture.Crew.Shipments.Count == 0);
            Assert.That(fixture.Owned(Ingot), Is.EqualTo(6));
            Assert.That(fixture.Market.Balance, Is.Zero, "General outbound shipments have no trade settlement.");
            int refused = 0;
            Assert.That(fixture.Crew.Shipments.TryOpen("refused-shipment", Store, Ingot, 4, At(0), (_, _, _) =>
            { refused++; return false; }), Is.True);
            fixture.Until(() => refused > 0);
            Assert.That(fixture.Crew.Shipments.OpenUnits("refused-shipment"), Is.EqualTo(4));
            Assert.That(fixture.Owned(Ingot), Is.EqualTo(6), "Rejected settlement must preserve the cargo.");
            var unbound = Fixture.Restore(fixture.Capture());
            for (int i = 0; i < 20; i++) unbound.Crew.Advance(.1);
            Assert.That(unbound.Crew.Shipments.OpenUnits("refused-shipment"), Is.EqualTo(4));
            Assert.That(unbound.Owned(Ingot), Is.EqualTo(6), "Restore cannot turn a required settlement into a general shipment.");
            Assert.That(unbound.Crew.Shipments.BindRestoredSettlement("refused-shipment", (_, _, cargo) => cargo.Consume()), Is.True);
            unbound.Until(() => unbound.Crew.Shipments.Count == 0);
            Assert.That(unbound.Owned(Ingot), Is.EqualTo(2));
            Assert.That(fixture.Crew.Shipments.Cancel("refused-shipment"), Is.True);
            Assert.That(fixture.Owned(Ingot), Is.EqualTo(6));
            var restored = Fixture.Restore(fixture.Capture());
            Assert.That(restored.Owned(Ingot), Is.EqualTo(6));
        }

        [Test]
        public static void QuoteAndCommandShareUnloadMoneyAndRestoredPendingLimits()
        {
            var fixture = new Fixture { Revenue = 28 };
            var offer = fixture.Market.ReadOrderQuote(Ore, TradeDirection.Buy, null, 8);
            Assert.That(offer.CanOrder, Is.True);
            Assert.That(offer.MaximumUnits, Is.EqualTo(8));
            fixture.UnloadAllowed = false;
            fixture = Fixture.Restore(fixture.Capture());
            offer = fixture.Market.ReadOrderQuote(Ore, TradeDirection.Buy, null, 1);
            Assert.That(offer.CanOrder, Is.False);
            Assert.That(offer.MaximumUnits, Is.Zero);
            Assert.That(fixture.Market.TryBuy(Ore, 1, out var error), Is.False);
            Assert.That(error, Is.EqualTo(offer.Reason));
            Assert.That(fixture.Market.Balance, Is.EqualTo(28));
            Assert.That(fixture.Owned(Ore), Is.Zero);
            fixture.UnloadAllowed = true;
            Assert.That(fixture.Market.ReadOrderQuote(Ore, TradeDirection.Buy, null, 6).CanOrder, Is.True);
            fixture.Revenue = 0; // Conditions can change after a panel has read its quote.
            offer = fixture.Market.ReadOrderQuote(Ore, TradeDirection.Buy, null, 6);
            Assert.That(offer.CanOrder, Is.False);
            Assert.That(fixture.Market.TryBuy(Ore, 6, out error), Is.False);
            Assert.That(error, Is.EqualTo(offer.Reason));
            fixture.Revenue = 28;
            Assert.That(fixture.Market.TryBuy(Ore, 6, out error), Is.True, error);
            Assert.That(fixture.Market.Balance, Is.EqualTo(10));
            Assert.That(fixture.Owned(Ore), Is.EqualTo(6));

            fixture = new Fixture { Revenue = long.MaxValue - 35 };
            Assert.That(fixture.Market.TrySell(Ingot, 4, Store, out error), Is.True, error);
            var legacy = fixture.Capture();
            legacy.Construction.shipments.Single().settlementRequired = false; // Older records omit this field.
            fixture = Fixture.Restore(legacy);
            offer = fixture.Market.ReadOrderQuote(Ingot, TradeDirection.Sell, Store, 2);
            Assert.That(offer.CanOrder, Is.False);
            Assert.That(offer.MaximumUnits, Is.EqualTo(1));
            Assert.That(fixture.Market.TrySell(Ingot, 2, Store, out error), Is.False);
            Assert.That(error, Is.EqualTo(offer.Reason));
            Assert.That(fixture.Market.Pending(Ingot), Is.EqualTo(4));
        }

        [Test]
        public static void CapturedLoadsStayWithTheirOrdersAcrossRestoreAndCancellation()
        {
            var fixture = new Fixture();
            Assert.That(fixture.Crew.Construction.Workforce.TryAdd("second-porter", At(0), 4), Is.True);
            Assert.That(fixture.Crew.Shipments.TryOpen("shipment-a", Store, Ingot, 4, At(0)), Is.True);
            Assert.That(fixture.Crew.Shipments.TryOpen("shipment-b", Store, Ingot, 4, At(0)), Is.True);
            fixture.Until(() => fixture.Worker(Porter).Bag.Count(Ingot) == 4 && fixture.Worker("second-porter").Bag.Count(Ingot) == 4);
            var saved = fixture.Capture();
            Assert.That(saved.Construction.shipments, Has.Length.EqualTo(2));
            foreach (var row in saved.Construction.shipments)
            {
                Assert.That(row.open, Is.EqualTo(4));
                Assert.That(row.loads, Has.Length.EqualTo(1));
                Assert.That(row.loads[0].units, Is.EqualTo(4));
            }
            Assert.That(saved.Construction.shipments.SelectMany(row => row.loads).Select(load => load.carrier).Distinct().Count(), Is.EqualTo(2));
            fixture = Fixture.Restore(saved);
            Assert.That(fixture.Crew.Shipments.Cancel("shipment-a"), Is.True);
            Assert.That(fixture.Owned(Ingot), Is.EqualTo(10));
            fixture = Fixture.Restore(fixture.Capture());
            Assert.That(fixture.Crew.Shipments.OpenUnits("shipment-b"), Is.EqualTo(4));
            fixture.Until(() => fixture.Crew.Shipments.Count == 0);
            Assert.That(fixture.Owned(Ingot), Is.EqualTo(6));
        }

        private sealed class Snapshot
        {
            internal ConstructionCheckpoint Construction;
            internal CaravanCheckpoint Trade;
            internal PlacementRequest[] Placements;
            internal long Revenue;
            internal bool UnloadAllowed;
        }

        private sealed class Fixture : IConstructionSpace, IFacilityWorld, IActorTravelWorld
        {
            private readonly WorldGridSimulation space = new(12, 1, new CellData(TerrainKind.Ground, CellArea.Interior),
                ContractFacilityContent.CompileGases());
            private readonly FacilitySimulation facilities;
            private readonly CaravanTrading trading;
            internal readonly WorkforceSimulation Crew;
            internal CaravanMarket Market => trading.Market;
            internal long Revenue;
            internal bool UnloadAllowed = true;

            internal Fixture(bool populate = true)
            {
                facilities = new FacilitySimulation(this, _ => false, (_, _, _) => false);
                Assert.That(facilities.TryRegisterItem(Ingot, Array.Empty<string>(), 1000, false), Is.True);
                Assert.That(facilities.TryRegisterItem(Ore, Array.Empty<string>(), 1000, false), Is.True);
                Crew = new WorkforceSimulation(this, facilities, this, new ActorPopulation());
                trading = new CaravanTrading(Crew.Shipments, () => Revenue, () => true, () => false, Contains,
                    (cell, item, units) => UnloadAllowed && Crew.CanDrop(cell, item, units), Crew.Construction.Ground.TryDrop);
                trading.Configure(new[] { new CaravanDefinition(Visitor, "교역 검증", new[] {
                    new CaravanOffer(Ingot, TradeDirection.Sell, 10, 7), new CaravanOffer(Ore, TradeDirection.Buy, 8, 3) }) });
                if (!populate) return;
                Assert.That(Crew.Construction.TryAddSupply(Store, At(8), 20, out var error), Is.True, error);
                Assert.That(Crew.Construction.TryDepositSupply(Store, Ingot, 10), Is.True);
                Assert.That(Crew.Construction.Workforce.TryAdd(Porter, At(0), 4), Is.True);
                Assert.That(Market.TryRequestVisit(Visitor, At(0), out error), Is.True, error);
            }

            internal Snapshot Capture() => new()
            {
                Construction = Crew.Capture(), Trade = trading.Capture(), Revenue = Revenue, UnloadAllowed = UnloadAllowed,
                Placements = space.Grid.Placements.Select(p => new PlacementRequest(p.Id, p.Origin, p.Footprint)).ToArray()
            };
            internal static Fixture Restore(Snapshot saved)
            {
                var fixture = new Fixture(false) { Revenue = saved.Revenue, UnloadAllowed = saved.UnloadAllowed };
                foreach (var placement in saved.Placements) Assert.That(fixture.space.TryPlace(placement, out _, out _), Is.True);
                fixture.Crew.Restore(saved.Construction, fixture.space.Grid, int.MaxValue);
                fixture.trading.Restore(saved.Trade, fixture.Contains, item => item == Ingot || item == Ore);
                return fixture;
            }
            internal void Until(Func<bool> condition)
            {
                for (int i = 0; i < 1000 && !condition(); i++) Crew.Advance(.1);
                Assert.That(condition(), Is.True);
            }
            internal ConstructionWorkerSnapshot Worker(string id)
            {
                Assert.That(Crew.Construction.Workforce.TryReadWorker(id, out var worker), Is.True);
                return worker;
            }
            internal int Owned(string item) => Crew.Construction.SupplySnapshots.Sum(s => s.Inventory.Count(item)) +
                Crew.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count(item)) +
                Crew.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count(item));

            public int CellCount => space.Grid.CellCount;
            public long GridRevision => space.Grid.Revision;
            public long EnvironmentRevision => space.Environment.Revision;
            public NavigationService Navigation => space.Navigation;
            public double WorkStepRemainder => 0;
            public double SimulatedWorkSeconds => 0;
            public bool Contains(CellCoord cell) => space.Grid.Contains(cell);
            public CellBoundary GetBoundary(BoundaryCoord edge) => space.Grid.GetBoundary(edge);
            public IReadOnlyList<PlacementRecord> GetPlacements(CellCoord cell) => space.Grid.GetPlacements(cell);
            public bool SupportsTraversal(TraversalPolicy policy) => policy.CanBind(space.Environment, out _);
            public bool TryReadApproach(string id, out WorkplaceApproach target) => facilities.TryReadApproach(id, out target);
            public bool IsCurrent(WorkplaceApproach target) => facilities.IsCurrent(target);
            public bool IsInSameRoom(CellCoord station, CellCoord stand) => Contains(station) && Contains(stand);
            public bool TryOpenDoor(BoundaryCoord edge) => false;
            public bool IsInterior(CellCoord cell) => Contains(cell);
            public bool HasBuildConnection(FacilityNetworkLayout definition, CellCoord cell, int rotation, PortMedium medium) => false;
            public bool CanIntroduceItem(string item, bool individual) => true;
            public bool HasEnvironmentChannel(string channel) => space.Environment.TryGetChannel(channel, out _);
            public bool CanPlace(PlacementRequest request, out GridFailure failure, bool allowResourceClearance = false) => space.Grid.CanPlace(request, out failure);
            public bool TryPlaceFootprint(PlacementRequest request, out GridChange change, out GridFailure failure, bool allowResourceClearance = false) => space.TryPlace(request, out change, out failure);
            public bool TryPlaceStockpile(string id, CellCoord cell, out GridChange change, out GridFailure failure) =>
                space.TryPlace(new PlacementRequest(id, cell, ConstructionSystem.StockpileShape), out change, out failure);
            public bool RemoveRegisteredPlacement(string id, out GridChange change, out GridFailure failure) => space.TryRemove(id, out change, out failure);
            public void Publish(GridChange change) { }
        }
    }
}
