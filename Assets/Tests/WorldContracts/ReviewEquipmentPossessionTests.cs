using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Combat;
using DungeonStory.World.Equipment;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.JourneyCare;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using DungeonStory.World.Travel;
using DungeonStory.World.WorldMap;
using NUnit.Framework;
using UnityEngine;
using Care = DungeonStory.World.JourneyCare.JourneyCare;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ReviewEquipmentPossessionTests
    {
        private const string Actor = "buyer", Bag = "bag", Store = "store";
        private sealed class Hands : IBodyAttachments
        {
            internal int Count = 1;
            public long AttachmentRevision(string actor) => Count;
            public string ReadBodyPlan(string actor) => "hands";
            public bool HasAttachment(string actor, string slot, string kind) => kind == "hand" && (slot == "left" || slot == "right");
            public bool CanUseAttachment(string actor, string slot, double minimum) => slot == "left" || Count == 2 && slot == "right";
            public void CollectCompatibleAttachments(string actor, string kind, double minimum, List<BodyAttachmentPoint> output)
            {
                output.Clear(); if (kind != "hand") return;
                output.Add(new BodyAttachmentPoint("left", 1));
                if (Count == 2) output.Add(new BodyAttachmentPoint("right", 1));
            }
        }
        private sealed class Routes : IEquipmentSupplyRoutes
        {
            public (long World, long Position) Revision(string actor) => (0, 0);
            public bool TryPickupCost(string actor, string container, out long cost) { cost = 1; return container == Store; }
            public bool TryFindStorage(string actor, string item, out string container, out long cost)
            { container = null; cost = 0; return false; }
        }
        private sealed class CombatWorld : IWeaponWorld
        {
            public bool TryReadCombatant(string actor, out CombatantStats value) { value = new CombatantStats(false); return true; }
            public bool TrySpendMana(string actor, double amount) => true;
            public bool TryApplyWeaponDamage(string target, uint seed, WeaponDamage damage) => true;
            public void ApplyWeaponStatus(WeaponEngagement engagement, AmmunitionEffects effects, double potency, double duration, double suppression, WeaponGasExposure airborne) { }
            public bool TryReserveAmmunition(string actor, string owner, string item, int maximum, out IWeaponAmmoClaim claim) { claim = null; return false; }
            public bool TryResumeAmmunition(string actor, string owner, string item, int units, out IWeaponAmmoClaim claim) { claim = null; return false; }
            public bool TryReturnAmmunition(string actor, string item, int units) => false;
            public bool TryDropWeapon(string actor, string instance, string site, int x, int y) => false;
            public void PullTarget(string target, WeaponEngagement context) { }
            public void PublishWeaponOutcome(WeaponOutcome outcome) { }
        }
        private static EquipmentDefinition Held(string item, double range = 0, double lifetime = 0)
        {
            var features = new List<EquipmentFeature>();
            if (range > 0)
            {
                var weapon = new WeaponSpec(item, new[] { new WeaponVerb(WeaponAttackKind.Melee, WeaponDamageKind.Slash, 10, 1, 1, 0) },
                    new[] { new WeaponRangeProfile(WeaponRangeBand.Contact, 1, 1), new WeaponRangeProfile(WeaponRangeBand.Near, 1, 1) },
                    range, Array.Empty<AmmunitionSpec>(), 0, 0, WeaponModes.Aimed, false, 0, 0, 0, 100,
                    new WeaponMaterialSpec("iron", 1, 1, 1, 1, 1), handling: new WeaponHandlingSettings(0, 0));
                features.Add(EquipmentFeatures.CombatWeapon(weapon));
            }
            if (lifetime > 0) features.Add(EquipmentFeatures.Lifecycle(lifetime, .1));
            return new EquipmentDefinition(item, item, item, new EquipmentLayer("held", 1),
                new[] { new EquipmentMountRequirement("hand") }, Array.Empty<string>(), features.ToArray(), 1, true);
        }
        private sealed class Outfit
        {
            internal readonly ItemInstances Items = new(_ => true);
            internal readonly Hands Body = new();
            internal readonly EquipmentRuntime Equipment;
            internal readonly EquipmentDefinition[] Definitions;
            internal readonly EquipmentPolicyDefinition Policy;
            internal Outfit(EquipmentDefinition[] definitions, EquipmentPolicyDefinition policy, int hands = 1)
            {
                Definitions = definitions; Policy = policy; Body.Count = hands;
                Items.RegisterContainer(Bag, new StockInventory(10, requiresIdentity: _ => true));
                Items.RegisterContainer(Store, new StockInventory(10, requiresIdentity: _ => true));
                Equipment = new EquipmentRuntime(Items, Body, _ => Bag, () => true, null, controlledActor: id => id == Actor);
                Equipment.Configure(definitions); Equipment.ConfigurePolicies(new[] { policy });
                Equipment.BindSupplyRoutes(new Routes()); Equipment.BindWeapons(new CombatWorld());
            }
            internal string Create(string item, string container = Store)
            { Assert.That(Items.TryCreate(container, item, out string id), Is.True); return id; }
            internal void Assign()
            { Assert.That(Equipment.Commands.TryAssignPolicy(new[] { Actor }, Policy.Id, .5, out var reason), Is.True, reason); }
            internal void FinishWork()
            {
                Assert.That(Equipment.Work.TryBeginWork(Actor, out var reason), Is.True, reason);
                Assert.That(Equipment.Work.TryReadTask(Actor, out var task), Is.True);
                Assert.That(Equipment.Work.Collect(task.Id, Actor, 1, out reason), Is.True, reason);
                Assert.That(Equipment.Work.AdvanceWear(task.Id, Actor, 1, out bool completed, out reason), Is.True, reason);
                Assert.That(completed, Is.True);
            }
            internal Outfit Reload()
            {
                var next = new Outfit(Definitions, Policy, Body.Count);
                next.Items.Restore(JsonUtility.FromJson<ItemSave>(JsonUtility.ToJson(new ItemSave { items = Items.Capture() })).items);
                next.Equipment.Restore(JsonUtility.FromJson<EquipmentCheckpoint>(JsonUtility.ToJson(Equipment.Capture())));
                return next;
            }
            internal void Combat(double seconds)
            {
                Equipment.AdvanceWeapons(seconds);
                Equipment.WeaponUse.AdvanceWeapon(new WeaponEngagement(Actor, "target", "home", 0, 0, 3, 0, true), seconds);
            }
        }
        [Serializable] private sealed class ItemSave { public SavedItemInstance[] items; }

        [Test]
        public void CombatSwitch_ReusesAwaitingReturnWeapon_AndRestoresBeforeAndAfterWear()
        {
            var policy = new EquipmentPolicyDefinition("short", "Short weapon", .5, new EquipmentPolicyRule("short", "sword"));
            var f = new Outfit(new[] { Held("spear", 4), Held("sword", 1) }, policy);
            string spear = f.Create("spear", Bag), sword = f.Create("sword");
            Assert.That(f.Equipment.TryWearInitial(Actor, spear, out var reason), Is.True, reason);
            f.Assign(); f.FinishWork();
            Assert.That(f.Equipment.Capture().returns.Single().instance, Is.EqualTo(spear));
            f.Combat(.2);
            Assert.That(f.Equipment.Capture().work.Single().combatSwitch, Is.True);
            Assert.That(f.Equipment.Capture().returns, Is.Empty);
            f = f.Reload(); f.Combat(.8);
            Assert.That(f.Equipment.Query.ReadLoadout(Actor).Single().Instance, Is.EqualTo(spear));
            f = f.Reload();
            Assert.That(f.Equipment.Query.ReadLoadout(Actor).Single().Instance, Is.EqualTo(spear));
            Assert.That(f.Items.Capture().Select(row => row.id), Is.EquivalentTo(new[] { spear, sword }));
        }

        [TestCase(1)]
        [TestCase(2)]
        public void CompetingHandRules_PreserveEarlierSatisfiedRule_AndResumeWhenAnotherHandWorks(int hands)
        {
            var policy = new EquipmentPolicyDefinition("guard", "Guard", .5,
                new EquipmentPolicyRule("weapon", "sword"), new EquipmentPolicyRule("shield", "shield"));
            var f = new Outfit(new[] { Held("sword"), Held("shield") }, policy, hands);
            string sword = f.Create("sword"), shield = f.Create("shield");
            f.Assign(); f.FinishWork();
            Assert.That(f.Equipment.Query.ReadLoadout(Actor).Single().Instance, Is.EqualTo(sword));
            if (hands == 1)
            {
                Assert.That(f.Equipment.Work.HasWork(Actor), Is.False);
                f = f.Reload();
                Assert.That(f.Equipment.Work.HasWork(Actor), Is.False);
                f.Body.Count = 2;
            }
            f.FinishWork();
            Assert.That(f.Equipment.Query.ReadLoadout(Actor).Select(row => row.Instance), Is.EquivalentTo(new[] { sword, shield }));
            Assert.That(f.Equipment.Work.HasWork(Actor), Is.False);
        }

        [Test]
        public void BrokenWear_KeepsPhysicalItemWithoutRepeatedNotifications()
        {
            var f = new Outfit(new[] { Held("glove", lifetime: 10) },
                new EquipmentPolicyDefinition("glove", "Glove", .5, new EquipmentPolicyRule("glove", "glove")));
            string id = f.Create("glove", Bag);
            Assert.That(f.Equipment.TryWearInitial(Actor, id, out var reason), Is.True, reason);
            int movement = 0, changes = 0;
            f.Equipment.BindMovementChanged(_ => movement++);
            f.Items.Changed += _ => changes++;
            f.Equipment.AdvanceWear(10);
            Assert.That(f.Items.TryRead(id, out var broken), Is.True);
            Assert.That(broken.Condition, Is.Zero);
            long revision = f.Items.Revision;
            int beforeMovement = movement, beforeChanges = changes;
            f.Equipment.AdvanceWear(20);
            Assert.That(f.Items.Revision, Is.EqualTo(revision));
            Assert.That(movement, Is.EqualTo(beforeMovement)); Assert.That(changes, Is.EqualTo(beforeChanges));
            Assert.That(f.Items.TryRead(id, out _), Is.True);
        }

        [Test]
        public void RepairStockObserver_SeesUnreservedRepairedItemAndCommittedMaterials()
        {
            var items = new ItemInstances(item => item == "coat");
            var stock = new StockExchange(5, _ => true, item => item == "coat");
            items.RegisterContainer(Store, stock.Inventory);
            Assert.That(items.TryCreate(Store, "coat", out string id), Is.True);
            Assert.That(items.TryWear(id, .75), Is.True);
            Assert.That(stock.Inventory.TryAdd("cloth", 2), Is.True);
            var input = StockLoad.FromRequirements(new[] { ("cloth", 1) }, row => row);
            Assert.That(items.TryReserveMaintenance(id, "repair", stock, input, default, false, 1, out var work), Is.True);
            long before = items.Revision;
            var observations = new List<bool>();
            stock.Inventory.Changed += () => observations.Add(items.TryRead(id, out var item) && !item.Reserved &&
                item.Condition == 1 && stock.Inventory.Count("cloth") == 1 && items.Revision > before && work.State == StockReservationState.Closed);
            Assert.That(work.Consume(), Is.True);
            Assert.That(observations, Is.Not.Empty);
            Assert.That(observations.All(value => value), Is.True);
            Assert.That(items.TryReserve(id, "next-owner", null, out var next), Is.True);
            Assert.That(next.Release(), Is.True);
            Assert.That(work.Consume(), Is.False);
        }

        private sealed class Travellers : IJourneyCareCharacters
        {
            public bool Exists(string actor) => true;
            public bool IsResident(string actor) => false;
            public bool IsDeployed(string actor) => false;
            public bool CanAct(string actor) => true;
            public double CarryingFactor(string actor) => 1;
            public bool TryReadResidentPack(string actor, out ITravelPack pack) { pack = null; return false; }
            public bool NeedsServing(string actor, string item) => false;
            public bool TryServe(string actor, ITravelPack donor, string item) => false;
            public string SelectRest(string actor, bool force) => null;
            public bool CanResumeRest(string activity, double elapsed, bool completed) => false;
            public bool AdvanceRest(string actor, string activity, double seconds, ref double elapsed, out bool completed) { completed = false; return false; }
            public void Record(string actor, string detail) { }
            public bool NeedsTreatment(string patient, string procedure) => false;
            public bool CanTreat(string clinician, string procedure) => false;
            public IJourneyTreatment TryBeginTreatment(string clinician, string patient, ITravelPack donor, string procedure) => null;
        }
        private sealed class Purchases
        {
            internal readonly ItemInstances Items = new(item => item == "coat");
            internal readonly StockInventory Stock = new(50, massGrams: Mass, requiresIdentity: item => item == "coat");
            internal readonly Care Care;
            internal readonly Dictionary<string, StockInventory> Packs = new();
            internal bool Local = true;
            private static int Mass(string item) => item == "coat" ? 15000 : 1000;
            internal Purchases(bool restore = false)
            {
                var map = HexWorld.Generate(new HexWorldDefinition(4, 3, 1, "plain",
                    new[] { new HexTerrain("plain", "Plain", 1, 1, true, 0x669944) },
                    new[] { new HexSiteRule("goal", "Goal", 1, 3, true) }), 81);
                var travel = new TravelSimulation(_ => 1);
                travel.Configure(map, new[] { new TravelPartyDefinition("traveller", "Traveller", "settlement", new TravelProfile("walk", 1)) });
                Care = new Care(travel.Parties, new Travellers(), Mass, _ => true, () => true, (stock, actor, _) => Packs.Add(actor, stock));
                Care.Configure(Array.Empty<JourneyCareDefinition>());
                Care.BindIndividualItems(Items, _ => Local ? ("home", 2, 3) : ((string, int, int)?)null);
                Items.RegisterContainer("purchases", Stock);
                if (!restore) Care.RestoreUnassistedVisitorPack(Actor, "traveller");
            }
            internal string AddCoat()
            { Assert.That(Items.TryCreate("purchases", "coat", out string id), Is.True); return id; }
            internal Purchases Reload()
            {
                var next = new Purchases(true);
                next.Care.Restore(JsonUtility.FromJson<JourneyCareCheckpoint>(JsonUtility.ToJson(Care.Capture())));
                next.Items.Restore(JsonUtility.FromJson<ItemSave>(JsonUtility.ToJson(new ItemSave { items = Items.Capture() })).items);
                return next;
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void PurchaseAndUnload_KeepIndividualIdentityConditionAndCountedGoodsAcrossRestore(bool mixed)
        {
            var f = new Purchases(); string id = f.AddCoat();
            Assert.That(f.Items.TryWear(id, .2), Is.True);
            if (mixed) Assert.That(f.Stock.TryAdd("food", 2), Is.True);
            Assert.That(f.Care.ReceivePurchases(Actor, f.Stock, true), Is.True);
            Assert.That(f.Stock.Total, Is.Zero);
            Assert.That(f.Items.TryRead(id, out var moved), Is.True);
            Assert.That(moved.Container, Is.EqualTo("journey-supply:" + Actor));
            Assert.That(moved.Reserved, Is.False);
            f = f.Reload();
            f.Local = false;
            Assert.That(f.Care.CanUnloadPersonalPack(Actor, (_, _) => true), Is.False);
            Assert.That(f.Care.UnloadPersonalPack(Actor, (_, _, _) => true), Is.False);
            f.Local = true;
            Assert.That(f.Items.TryReserve(id, "other", null, out var held), Is.True);
            Assert.That(f.Care.CanUnloadPersonalPack(Actor, (_, _) => true), Is.False);
            Assert.That(f.Care.UnloadPersonalPack(Actor, (_, _, _) => true), Is.False);
            Assert.That(held.Release(), Is.True);
            var ground = new StockInventory(25);
            Assert.That(f.Care.CanUnloadPersonalPack(Actor, ground.CanAdd), Is.True);
            Assert.That(f.Care.UnloadPersonalPack(Actor, (_, _, claim) => claim.Collect(ground)), Is.True);
            Assert.That(ground.Count("food"), Is.EqualTo(mixed ? 2 : 0));
            Assert.That(f.Items.TryRead(id, out var dropped), Is.True);
            Assert.That(dropped.Condition, Is.EqualTo(.8).Within(1e-9)); Assert.That(dropped.Reserved, Is.False);
            Assert.That(ItemInstances.TryReadLooseLocation(dropped.Container, out var site, out int x, out int y), Is.True);
            Assert.That((site, x, y), Is.EqualTo(("home", 2, 3)));
            Assert.That(f.Items.Capture().Length, Is.EqualTo(1)); Assert.That(f.Care.Capture().packs, Is.Empty);
        }

        [Test]
        public void PurchaseRejection_ReservedIndividualOrMixedOverweightMovesNothing()
        {
            var f = new Purchases(); string first = f.AddCoat();
            Assert.That(f.Stock.TryAdd("food", 2), Is.True);
            Assert.That(f.Items.TryReserve(first, "other", null, out var held), Is.True);
            Assert.That(f.Care.ReceivePurchases(Actor, f.Stock, true), Is.False);
            Assert.That(f.Stock.Count("food"), Is.EqualTo(2)); Assert.That(f.Packs[Actor].Total, Is.Zero);
            Assert.That(held.Release(), Is.True);
            f.AddCoat();
            Assert.That(f.Care.ReceivePurchases(Actor, f.Stock, true), Is.False);
            Assert.That(f.Stock.Total, Is.EqualTo(4)); Assert.That(f.Packs[Actor].Total, Is.Zero);
        }

        [Test]
        public void UnpaidShopEvacuation_DropsUnreservedIdentity_AndRestoreKeepsItAvailable()
        {
            const string shelf = "review-equipment-shelf", checkout = "review-equipment-checkout";
            var world = PatronageTests.World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                routine.FindProperty("workSeconds").floatValue = 1000000;
                routine.FindProperty("freeSeconds").floatValue = 0;
            }, height: 3);
            Assert.That(world.Facilities.TryPlaceForSetup(shelf, "shop-shelf", new CellCoord(3, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryPlaceForSetup(checkout, "shop-checkout", new CellCoord(12, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryConfigureShelf(shelf, EquipmentWorldTests.Shirt, 1, out reason), Is.True, reason);
            Assert.That(world.Residents.TrySetWorkPriority(ResidentNeedTests.Person, ResidentWorkKinds.Checkout, 0), Is.True);
            Assert.That(world.TryCreateIndividualItemForSetup(shelf, EquipmentWorldTests.Shirt, out string id), Is.True);
            Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10, 1), Is.True);
            var ambient = new EnvironmentStepInputs(20, 70);
            for (int i = 0; i < 1200 && world.Shops.Customers.All(row => row.BasketUnits == 0); i++) world.Tick(.1, ambient);
            Assert.That(world.Shops.Customers.Single().BasketUnits, Is.EqualTo(1));
            world.Shops.BeginEvacuation();
            for (int i = 0; i < 1200 && world.Shops.TotalExited == 0; i++) world.Tick(.1, ambient);
            Assert.That(world.Shops.TotalExited, Is.EqualTo(1));
            Assert.That(world.IndividualItems.TryRead(id, out var dropped), Is.True);
            Assert.That(dropped.Reserved, Is.False);
            Assert.That(ItemInstances.TryReadLooseLocation(dropped.Container, out _, out _, out _), Is.True);
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
            Assert.That(saved.itemInstances.Single(row => row.id == id).reservation, Is.Null.Or.Empty);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out reason), Is.True, reason);
            Assert.That(restored.IndividualItems.TryRead(id, out dropped), Is.True);
            Assert.That(dropped.Reserved, Is.False);
            Assert.That(restored.Shops.Revenue, Is.Zero);
        }
    }
}
