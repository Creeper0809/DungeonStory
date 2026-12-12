using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Combat;
using DungeonStory.World.Equipment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class JourneyPossessionLifecycleTests
    {
        private const string Route = "visitors", Identity = "returning-visitors";
        private static readonly HexCoord From = new(-1, 0), To = new(1, 0);
        private static readonly string[] Outfit = { "shirt", "blade" };
        private static bool IsIndividual(string item) => item != "rations";

        private sealed class Body : IBodyAttachments
        {
            public long AttachmentRevision(string actor) => 0;
            public string ReadBodyPlan(string actor) => "body";
            public bool HasAttachment(string actor, string slot, string kind) => slot == "chest" && kind == "torso" || slot == "right" && kind == "hand";
            public bool CanUseAttachment(string actor, string slot, double minimumFunction) => slot == "chest" || slot == "right";
            public void CollectCompatibleAttachments(string actor, string kind, double minimumFunction, List<BodyAttachmentPoint> points)
            { points.Clear(); if (kind == "torso") points.Add(new BodyAttachmentPoint("chest", 1)); if (kind == "hand") points.Add(new BodyAttachmentPoint("right", 1)); }
        }
        // This fixture has only non-resident visitors, so no local workforce owns these IDs.
        private sealed class NoLocalWorkers : IResidentWork
        {
            public bool TryPlanActivityPositionAvoiding(string actor, CellCoord destination, Predicate<CellCoord> allowed, out long cost, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
            { cost=0; return false; } // There are no locally owned workers to route.
            public bool ContainsWorker(string id) => false;
            public bool HasWork => false;
            public long ExpandedNodes => 0;
            public bool TryObserveForRoutine(string id, out IRoutineWorker view) { view = null; return false; }
            public bool ClaimForRoutine(string id, bool restoring, Func<bool> acceptsCommands, Func<bool> mayBuildAfterDelivery) => false;
            public bool ReleaseFromRoutine(string id) => false;
            public bool InterruptForRoutine(string id) => false;
            public bool TryAssignAvailableWork(string id, FieldWork allowed) => false;
            public void ClearEvacuationRoutes() { }
            public bool TryPlanEvacuation(string id, Predicate<CellCoord> isSafe, bool allowSearch, out CellCoord destination, out bool deferred) { destination = default; deferred = false; return false; }
            public MovementResult MoveForEvacuation(string id, CellCoord destination, double seconds) => MovementResult.Unreachable;
            public bool TryFindActivityPosition(string actor, Predicate<CellCoord> matches, out CellCoord cell, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) { cell = default; return false; }
            public MovementResult TryMoveForActivity(string id, CellCoord destination, double seconds, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) => MovementResult.Unreachable;
            public bool TryPlanActivityFacility(string workerId, string facilityId, out long cost, bool requireSameRoom = false, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) { cost = 0; return false; }
            public void ReadActivityFacilityCosts(string workerId, IReadOnlyList<string> facilities, IList<long?> costs, bool requireSameRoom = false, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
            {
                costs.Clear();
                for (int i = 0; i < facilities.Count; i++)
                    costs.Add(TryPlanActivityFacility(workerId, facilities[i], out long cost, requireSameRoom, acceptHeldCargo) ? cost : (long?)null);
            }
            public bool TrySelectActivityFacility(string workerId, IReadOnlyList<string> facilities, out int selected, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork)
            {
                selected = -1;
                long best = long.MaxValue;
                for (int i = 0; i < facilities.Count; i++)
                    if (TryPlanActivityFacility(workerId, facilities[i], out long cost, acceptHeldCargo: acceptHeldCargo) && cost < best)
                    { selected = i; best = cost; }
                return selected >= 0;
            }
            public bool TryBeginActivityFacility(string workerId, string facilityId, out long cost, bool acceptHeldCargo = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) { cost = 0; return false; }
            public MovementResult TryApproachFacilityForActivity(string id, string facilityId, double seconds, bool acceptHeldCargo = false, bool requireSameRoom = false, TraversalAccessScope accessScope = TraversalAccessScope.GeneralWork) => MovementResult.Unreachable;
            public MovementResult ApproachStationInRoom(string id, string facilityId, double seconds) => MovementResult.Unreachable;
            public void StopActivityMovement(string id) { }
        }
        [Serializable] private sealed class Snapshot
        {
            public SavedVisitingBody[] bodies;
            public ResidentCheckpoint residents;
            public TravelCheckpoint travel;
            public JourneyPopulationCheckpoint people;
            public SavedItemInstance[] items;
            public EquipmentCheckpoint equipment;
        }
        private sealed class Fixture
        {
            internal readonly ItemInstances Items = new(IsIndividual);
            internal readonly Dictionary<string, StockInventory> Bags = new(StringComparer.Ordinal);
            internal readonly ActorPopulation Actors;
            internal readonly ResidentSimulation Residents;
            internal readonly EquipmentRuntime Equipment;
            internal readonly TravelSimulation Travel = new(_ => 1);
            internal readonly JourneyPopulation People;
            internal Fixture()
            {
                Actors = new ActorPopulation(acceptsEquipment: item => Outfit.Contains(item), receiveEquipment: Receive,
                    readEquipment: actor => Equipment.ReadItemDefinitions(actor), ownsPersonalItems: actor => Items.HasItems(Key(actor)));
                Equipment = new EquipmentRuntime(Items, new Body(), actor => Items.HasContainer(Key(actor)) ? Key(actor) : null, () => true, null);
                var weapon = new WeaponSpec("blade", new[] { new WeaponVerb(WeaponAttackKind.Melee, WeaponDamageKind.Slash, 10, 1, 1, 0) },
                    new[] { new WeaponRangeProfile(WeaponRangeBand.Contact, 1, 1) }, 1, Array.Empty<AmmunitionSpec>(), 0, 0, WeaponModes.Aimed,
                    false, 0, 0, 0, 100, new WeaponMaterialSpec("iron", 1, 1, 1, 1, 1));
                Equipment.Configure(new[] {
                    new EquipmentDefinition("shirt", "shirt", "Shirt", new EquipmentLayer("outer", 1), new[] { new EquipmentMountRequirement("torso") }, new[] { "torso" }, Array.Empty<EquipmentFeature>()),
                    new EquipmentDefinition("blade", "blade", "Blade", new EquipmentLayer("held", 2), new[] { new EquipmentMountRequirement("hand") }, Array.Empty<string>(), new[] { EquipmentFeatures.CombatWeapon(weapon) }) });
                Residents = new ResidentSimulation(new NoLocalWorkers(), null, null, null, null);
                Travel.Configure(HexWorld.Generate(new HexWorldDefinition(3, 2, 1, "plain", new[] { new HexTerrain("plain", "Plain", 1, 1, true, 0x669944) }, new[] { new HexSiteRule("goal", "Goal", 1, 2, true) }), 81),
                    new[] { new TravelPartyDefinition(Route, "Visitors", "outside", new TravelProfile("walking", 1)) });
                People = new JourneyPopulation(Actors, Residents, Travel.Parties, _ => false, Equipment.CanEndActor, Equipment.EndActor);
            }
            internal static string Key(string actor) => IndividualContainerKey.Character(actor);
            private void EnsureBag(string actor)
            {
                if (Items.HasContainer(Key(actor))) return;
                Assert.That(Actors.HasIdentity(actor), Is.True, "A personal physical container must retain its actual character owner.");
                var bag = new StockInventory(8, requiresIdentity: IsIndividual);
                Bags.Add(actor, bag); Items.RegisterContainer(Key(actor), bag);
            }
            private bool Receive(string actor, IReadOnlyList<string> definitions)
            { EnsureBag(actor); return Equipment.TryGrantInitial(actor, definitions); }
            internal string Depart(HexCoord destination)
            {
                Assert.That(People.TryDepart(Route, Identity, 2, CharacterAllegiance.Neutral, Outfit, From, destination, out var party, out var reason), Is.True, reason);
                foreach (var actor in Members(party))
                    Assert.That(Equipment.Commands.TrySelectWeaponMode(actor, WeaponFireMode.Aimed, 0, out reason), Is.True, reason);
                return party;
            }
            internal IReadOnlyList<string> Members(string party)
            { Assert.That(Travel.Parties.TryRead(party, out var row), Is.True); return row.Members; }
            internal void Return(string party)
            {
                Travel.Advance(20);
                Assert.That(Travel.Parties.TryRead(party, out var row) && row.Arrived, Is.True);
                Assert.That(Travel.Parties.TryRedirect(party, From, out var reason), Is.True, reason);
                Travel.Advance(20);
                Assert.That(Travel.Parties.TryRead(party, out row) && row.Arrived && row.Cell == From, Is.True);
            }
            internal Fixture Reload()
            {
                var snapshot = new Snapshot { bodies = Actors.RemoteMembers.Select(actor => new SavedVisitingBody { id = actor.Id, body = actor.CaptureBody() }).ToArray(),
                    residents = Residents.Capture(), travel = Travel.Capture(), people = People.Capture(), items = Items.Capture(), equipment = Equipment.Capture() };
                snapshot = JsonUtility.FromJson<Snapshot>(JsonUtility.ToJson(snapshot));
                var next = new Fixture();
                foreach (var actor in snapshot.bodies) Assert.That(next.Actors.TryRegisterRemote(actor.id, actor.body), Is.True);
                next.Residents.Restore(snapshot.residents, int.MaxValue);
                next.Travel.Restore(snapshot.travel);
                next.People.Restore(snapshot.people, _ => false);
                next.People.BindRestored();
                foreach (var item in snapshot.items)
                    if (IndividualContainerKey.TryReadCharacter(item.container, out var actor)) next.EnsureBag(actor);
                next.Items.Restore(snapshot.items);
                next.Equipment.Restore(snapshot.equipment);
                return next;
            }
            internal void AssertGone(params string[] actors)
            {
                foreach (var actor in actors)
                {
                    Assert.That(Actors.HasIdentity(actor), Is.False);
                    Assert.That(Residents.Residents.TryReadAllegiance(actor, out _), Is.False);
                    Assert.That(Items.HasContainer(Key(actor)), Is.False);
                    Assert.That(Equipment.Query.ReadLoadout(actor), Is.Empty);
                }
                Assert.That(Items.Capture(), Is.Empty);
                Assert.That(Equipment.Capture().equipped, Is.Empty);
                Assert.That(Equipment.Capture().work, Is.Empty);
                Assert.That(Equipment.Capture().weapons, Is.Empty);
                Assert.That(Travel.Capture().parties, Is.Empty);
            }
        }

        [Test]
        public void EquippedVisitors_ReturnAndEnd_ThenJsonReloadWithoutOrphanPossessions()
        {
            var f = new Fixture(); var party = f.Depart(To); var members = f.Members(party).ToArray();
            Assert.That(f.Items.Capture().Length, Is.EqualTo(4));
            Assert.That(f.Equipment.Capture().weapons.Length, Is.EqualTo(2));
            f = f.Reload(); f.Return(party);
            Assert.That(f.People.TryEndJourney(party, out var reason), Is.True, reason);
            f.AssertGone(members); f.Reload().AssertGone(members);
        }
        [Test]
        public void DepartureRouteRejection_RetiresPreparedItems_AndSameIdentityRetryHasNoDuplicates()
        {
            var f = new Fixture();
            Assert.That(f.People.TryDepart(Route, Identity, 2, CharacterAllegiance.Hostile, Outfit, From, new HexCoord(100, 100), out _, out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            f.AssertGone(Identity + ":0", Identity + ":1");
            f = f.Reload(); var party = f.Depart(To); var members = f.Members(party).ToArray();
            Assert.That(f.Items.Capture().Length, Is.EqualTo(4));
            Assert.That(f.Items.Capture().Select(item => item.id).Distinct().Count(), Is.EqualTo(4));
            f = f.Reload(); f.Return(party);
            Assert.That(f.People.TryEndJourney(party, out reason), Is.True, reason);
            f.Reload().AssertGone(members);
        }
        [TestCase(false)]
        [TestCase(true)]
        public void ExternalReservation_RejectsWholePartyEndWithoutPartialRemoval(bool countedStock)
        {
            var f = new Fixture(); var party = f.Depart(To); var members = f.Members(party).ToArray(); f.Return(party);
            Action release;
            if (countedStock)
            {
                Assert.That(f.Bags[members[1]].TryAdd("rations", 1), Is.True);
                Assert.That(f.Bags[members[1]].TryReserve("other-activity", "rations", 1, out var claim), Is.True);
                release = () => Assert.That(claim.Release(), Is.True);
            }
            else
            {
                Assert.That(f.Items.TryCreate(Fixture.Key(members[1]), "trinket", out var extra), Is.True);
                Assert.That(f.Items.TryReserve(extra, "other-activity", null, out var claim), Is.True);
                release = () => Assert.That(claim.Release(), Is.True);
            }
            var ids = f.Items.Capture().Select(item => item.id).ToArray();
            Assert.That(f.People.TryEndJourney(party, out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(f.Members(party), Is.EquivalentTo(members));
            Assert.That(f.Items.Capture().Select(item => item.id), Is.EquivalentTo(ids));
            Assert.That(f.Equipment.Capture().equipped.Length, Is.EqualTo(4));
            Assert.That(f.Equipment.Capture().weapons.Length, Is.EqualTo(2));
            foreach (var actor in members)
            {
                Assert.That(f.Actors.TryFindRemote(actor, out _), Is.True);
                Assert.That(f.Residents.Residents.TryReadAllegiance(actor, out _), Is.True);
            }
            release(); Assert.That(f.People.TryEndJourney(party, out reason), Is.True, reason);
            f.AssertGone(members); f.Reload().AssertGone(members);
        }
    }
}
