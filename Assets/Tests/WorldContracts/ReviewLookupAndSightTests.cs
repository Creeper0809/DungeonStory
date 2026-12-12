using System;
using DungeonStory.World.Combat;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Inventory;
using DungeonStory.World.Spatial;
using DungeonStory.World.Tactics;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ReviewLookupAndSightTests
    {
        private sealed class Space : IFacilityWorld
        {
            private readonly WorldGridSimulation space = new(10, 1, new CellData(TerrainKind.Ground, CellArea.Interior),
                ContractFacilityContent.CompileGases());
            public double WorkStepRemainder => 0;
            public double SimulatedWorkSeconds => 0;
            public bool CanIntroduceItem(string item, bool individual) => true;
            public bool HasEnvironmentChannel(string channel) => space.Environment.TryGetChannel(channel, out _);
            public bool RemoveRegisteredPlacement(string id, out GridChange change, out GridFailure failure) => space.TryRemove(id, out change, out failure);
            public bool CanPlace(PlacementRequest request, out GridFailure failure, bool allowResourceClearance = false) => space.Grid.CanPlace(request, out failure);
            public bool TryPlaceFootprint(PlacementRequest request, out GridChange change, out GridFailure failure, bool allowResourceClearance = false) => space.TryPlace(request, out change, out failure);
            public void Publish(GridChange change) { }
        }
        [TestCase("rack")]
        [TestCase("rack:west:2")]
        [TestCase("창고:서쪽")]
        public void FacilityKey_RoundTripsTheEntireIdentity(string id)
        {
            Assert.That(IndividualContainerKey.TryReadFacility(IndividualContainerKey.Facility(id), out var restored), Is.True);
            Assert.That(restored, Is.EqualTo(id));
        }
        [TestCase(null)]
        [TestCase("")]
        [TestCase(" ")]
        [TestCase("facility:")]
        [TestCase("facility:   ")]
        [TestCase("character:rack")]
        [TestCase("Facility:rack")]
        public void FacilityKey_RejectsMissingOrWrongOwner(string key)
        {
            Assert.That(IndividualContainerKey.TryReadFacility(key, out _), Is.False);
        }
        [Test]
        public void PickupLookup_ResolvesOnlyCurrentHaulingFacilityAndPreservesColonIdentity()
        {
            var space = new Space();
            var simulation = new FacilitySimulation(space, _ => false, (_, _, _) => false);
            ContractFacilityContent.Register(simulation);
            const string warehouse = "rack:west:2", table = "dining:west";
            Assert.That(simulation.Facilities.TryPlaceForSetup(warehouse, "warehouse", new CellCoord(2, 0), 0, out var reason), Is.True, reason);
            Assert.That(simulation.Facilities.TryPlaceForSetup(table, "table", new CellCoord(0, 0), 0, out reason), Is.True, reason);
            var key = IndividualContainerKey.Facility(warehouse);
            Assert.That(simulation.TryResolveIndividualPickup(key, out var found), Is.True);
            Assert.That(found, Is.EqualTo(warehouse));
            foreach (var invalid in new[] { null, "", " ", "facility:", "facility:   ", "facility:unknown", "facility:rack", "character:" + warehouse, "Facility:" + warehouse, IndividualContainerKey.Facility(table) })
            {
                Assert.That(simulation.TryResolveIndividualPickup(invalid, out found), Is.False, invalid);
                Assert.That(found, Is.Null);
            }
            Assert.That(space.RemoveRegisteredPlacement(warehouse, out _, out _), Is.True);
            simulation.Removed(warehouse);
            Assert.That(simulation.TryResolveIndividualPickup(key, out found), Is.False);
            Assert.That(found, Is.Null);
        }
        private static FiringPositionSearch Search(params CellCoord[] candidates) =>
            (Predicate<CellCoord> matches, out CellCoord result) =>
            {
                foreach (var cell in candidates) if (matches(cell)) { result = cell; return true; }
                result = default; return false;
            };
        private static WeaponSpec Weapon() => new("lookup-sight",
            new[] { new WeaponVerb(WeaponAttackKind.Melee, WeaponDamageKind.Blunt, 1, 0, 1, 1) },
            new[] { new WeaponRangeProfile(WeaponRangeBand.Medium, 1, 1) }, 18, Array.Empty<AmmunitionSpec>(),
            0, 0, WeaponModes.Aimed, false, 0, 0, 0, 100, new WeaponMaterialSpec("test", 1, 1, 1, 1, 1));
        [TestCase(false)]
        [TestCase(true)]
        public void FiringPosition_OutOfReachNeverQueriesSight(bool armed)
        {
            int calls = 0;
            var weapon = armed ? Weapon() : null;
            Assert.That(EngagementExecutor.TryFindPosition(default, 18, weapon,
                Search(new CellCoord(19, 0), new CellCoord(19, 19)), (_, _) => { calls++; return true; }, out _), Is.False);
            Assert.That(calls, Is.Zero);
        }
        [Test]
        public void FiringPosition_UnsupportedWeaponBandNeverQueriesSight()
        {
            int calls = 0;
            Assert.That(EngagementExecutor.TryFindPosition(default, 18, Weapon(), Search(new CellCoord(3, 0)),
                (_, _) => { calls++; return true; }, out _), Is.False);
            Assert.That(calls, Is.Zero);
        }
        [TestCase(false)]
        [TestCase(true)]
        public void FiringPosition_LegalRangeStillRequiresSight(bool visible)
        {
            int calls = 0;
            var legal = new CellCoord(8, 0);
            Assert.That(EngagementExecutor.TryFindPosition(default, 18, Weapon(), Search(new CellCoord(19, 0), legal),
                (from, _) => { Assert.That(from, Is.EqualTo(legal)); calls++; return visible; }, out var result), Is.EqualTo(visible));
            Assert.That(calls, Is.GreaterThan(0));
            if (visible) Assert.That(result, Is.EqualTo(legal));
        }
    }
}
