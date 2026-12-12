using System;
using System.Collections.Generic;
using DungeonStory.World.Equipment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class EquipmentLoadoutTests
    {
        private sealed class Body : IBodyAttachments
        {
            public bool Functional = true;
            public long AttachmentRevision(string actor) => Functional ? 1 : 2;
            public string ReadBodyPlan(string actor) => "test-body";
            public bool HasAttachment(string actor, string slot, string kind) =>
                kind == "hand" && (slot == "left" || slot == "right") || kind == "torso" && slot == "chest";
            public bool CanUseAttachment(string actor, string slot, double minimumFunction) =>
                (slot == "left" || slot == "right" || slot == "chest") && (Functional ? 1 : 0) >= minimumFunction;
            public void CollectCompatibleAttachments(string actor, string kind, double minimumFunction, List<BodyAttachmentPoint> output)
            {
                output.Clear();
                foreach (var slot in new[] { "left", "right", "chest" })
                    if (HasAttachment(actor, slot, kind) && CanUseAttachment(actor, slot, minimumFunction))
                        output.Add(new BodyAttachmentPoint(slot, Functional ? 1 : 0));
            }
        }

        private sealed class Fixture
        {
            public readonly ItemInstances Items = new ItemInstances(_ => true);
            public readonly StockInventory Stock = new StockInventory(20, requiresIdentity: _ => true);
            public readonly StockInventory Bag = new StockInventory(20, requiresIdentity: _ => true);
            public readonly Body Body = new Body();
            public readonly List<string> Logs = new List<string>();
            public readonly EquipmentRuntime Runtime;
            public bool Controlled = true;
            public Fixture(params EquipmentDefinition[] definitions)
            {
                Items.RegisterContainer("stock", Stock);
                Items.RegisterContainer("bag", Bag);
                Runtime = new EquipmentRuntime(Items, Body, _ => "bag", () => true, (actor, message) => Logs.Add(message), controlledActor: _ => Controlled);
                Runtime.Configure(definitions);
            }
            public string Create(string item)
            {
                Assert.That(Items.TryCreate("stock", item, out var id), Is.True);
                return id;
            }
            public void Equip(string id)
            {
                Assert.That(Runtime.Commands.TryRequestEquip("actor", id, out var reason), Is.True, reason);
                Assert.That(Runtime.Work.TryReadTask("actor", out var task), Is.True);
                Assert.That(Runtime.Work.Collect(task.Id, "actor", 1, out reason), Is.True, reason);
                Assert.That(Runtime.Work.AdvanceWear(task.Id, "actor", 1, out var done, out reason), Is.True, reason);
                Assert.That(done, Is.True);
            }
        }

        private static EquipmentDefinition Clothing(string item, string layer, int order, EquipmentFeature feature = null) =>
            new EquipmentDefinition(item, item, item, new EquipmentLayer(layer, order),
                new[] { new EquipmentMountRequirement("torso", minimumFunction: 0.5) }, new[] { "torso" },
                feature == null ? Array.Empty<EquipmentFeature>() : new[] { feature });
        private static EquipmentDefinition Weapon(string item, string layer, int hands) =>
            new EquipmentDefinition(item, item, item, new EquipmentLayer(layer, 4),
                new[] { new EquipmentMountRequirement("hand", hands, 0.5) }, Array.Empty<string>(),
                new[] { EquipmentFeatures.PersonalWeapon(new CharacterAttack(0.4, 1, 2)) });

        [Test]
        public void Clothing_DistinctLayersOverlap_SameLayerRejectsAnotherItem()
        {
            var f = new Fixture(Clothing("underwear", "inner", 0), Clothing("shirt", "middle", 1),
                Clothing("armor", "outer", 2), Clothing("second-shirt", "middle", 1));
            f.Equip(f.Create("underwear"));
            f.Equip(f.Create("shirt"));
            f.Equip(f.Create("armor"));
            var second = f.Create("second-shirt");
            Assert.That(f.Runtime.Query.ReadLoadout("actor").Count, Is.EqualTo(3));
            Assert.That(f.Runtime.Query.EvaluateEquip("actor", second).Allowed, Is.False);
            Assert.That(f.Runtime.Commands.TryRequestEquip("actor", second, out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(f.Logs.Count, Is.EqualTo(3));
        }

        [Test]
        public void PlayerCommands_RecheckControlWithoutChangingItems_InitialNpcOutfitUsesLifecyclePort()
        {
            var shirt = Clothing("shirt", "middle", 1); var armor = Clothing("armor", "outer", 2);
            var f = new Fixture(shirt, armor); var worn = f.Create("shirt"); f.Equip(worn);
            var pending = f.Create("armor");
            Assert.That(f.Runtime.Commands.TryRequestEquip("actor", pending, out _), Is.True);
            f.Controlled = false;
            Assert.That(f.Runtime.Commands.TryCancelEquipOrder("actor", out _), Is.False);
            Assert.That(f.Runtime.Commands.TryUnequip("actor", worn, out _), Is.False);
            Assert.That(f.Runtime.Commands.TryRequestEquip(null, pending, out _), Is.False);
            Assert.That(f.Runtime.Query.EvaluateEquip("actor", pending).Allowed, Is.False);
            Assert.That(f.Runtime.Query.ReadLoadout("actor").Count, Is.EqualTo(1));
            Assert.That(f.Items.TryRead(pending, out var held) && held.Reserved, Is.True);
            Assert.That(f.Items.TryCreate("bag", "armor", out var npcItem), Is.True);
            Assert.That(f.Runtime.TryWearInitial("npc", npcItem, out var reason), Is.True, reason);
            Assert.That(f.Runtime.Query.ReadLoadout("npc").Count, Is.EqualTo(1));
            Assert.That(f.Runtime.Commands.TryUnequip("npc", npcItem, out _), Is.False);
            f.Controlled = true;
            Assert.That(f.Runtime.Commands.TryCancelEquipOrder("actor", out _), Is.True);
            Assert.That(f.Items.TryRead(pending, out held) && !held.Reserved, Is.True);
        }
        private static EquipmentRuntime MassLimited(Func<double> factor, out ItemInstances items, out string id)
        {
            items = new ItemInstances(_ => true);
            items.RegisterContainer("stock", new StockInventory(20, requiresIdentity: _ => true));
            items.RegisterContainer("bag", new StockInventory(1, massGrams: _ => 750, requiresIdentity: _ => true));
            var runtime = new EquipmentRuntime(items, new Body(), _ => "bag", () => true, null, carryingFactor: _ => factor());
            runtime.Configure(new[] { Clothing("armor", "outer", 1) });
            Assert.That(items.TryCreate("stock", "armor", out id), Is.True);
            return runtime;
        }
        [TestCase(.5, false)]
        [TestCase(2, true)]
        public void CarryingLimit_UsesTheSameBodyFactorForPlanningReservationAndPickup(double factor, bool allowed)
        {
            var runtime = MassLimited(() => factor, out var items, out var id);
            Assert.That(runtime.Query.EvaluateEquip("actor", id).Allowed, Is.EqualTo(allowed));
            Assert.That(runtime.Commands.TryRequestEquip("actor", id, out var reason), Is.EqualTo(allowed));
            if (!allowed) { Assert.That(reason, Is.Not.Empty); return; }
            Assert.That(runtime.Work.TryReadTask("actor", out var task), Is.True);
            Assert.That(runtime.Work.Collect(task.Id, "actor", factor, out reason), Is.True, reason);
            Assert.That(items.TryRead(id, out var physical) && physical.Container == "bag", Is.True);
            Assert.That(items.CanReceive("bag", "armor", factor), Is.False, "A high body factor retains the common physical bag ceiling.");
        }
        [Test]
        public void CarryingLimit_DropAfterReservationRejectsPickup_AndCancellationReleasesTheClaim()
        {
            double factor = 2;
            var runtime = MassLimited(() => factor, out var items, out var id);
            Assert.That(runtime.Commands.TryRequestEquip("actor", id, out _), Is.True);
            Assert.That(runtime.Work.TryReadTask("actor", out var task), Is.True);
            factor = .5;
            Assert.That(runtime.Work.Collect(task.Id, "actor", factor, out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(items.TryRead(id, out var held) && held.Container == "stock" && held.Reserved, Is.True);
            Assert.That(runtime.Commands.TryCancelEquipOrder("actor", out _), Is.True);
            Assert.That(items.TryRead(id, out held) && !held.Reserved, Is.True);
        }

        [Test]
        public void TwoHandedWeapon_ClaimsBothHands_RejectsWeaponOnDifferentLayer()
        {
            var f = new Fixture(Weapon("greatsword", "weapon", 2), Weapon("dagger", "alternate", 1));
            f.Equip(f.Create("greatsword"));
            var dagger = f.Create("dagger");
            Assert.That(f.Runtime.Query.ReadLoadout("actor")[0].Bindings.Count, Is.EqualTo(2));
            Assert.That(f.Runtime.Query.EvaluateEquip("actor", dagger).Allowed, Is.False);
            Assert.That(f.Runtime.Commands.TryRequestEquip("actor", dagger, out _), Is.False);
            Assert.That(f.Runtime.Query.TryReadAttack("actor", out var attack), Is.True);
            Assert.That(attack.InjuryFraction, Is.EqualTo(0.4));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void CancelEquip_BeforeOrAfterCollection_PreservesItemAtCurrentLocation(bool collect)
        {
            var f = new Fixture(Clothing("shirt", "middle", 1));
            var id = f.Create("shirt");
            Assert.That(f.Runtime.Commands.TryRequestEquip("actor", id, out _), Is.True);
            Assert.That(f.Runtime.Work.TryReadTask("actor", out var task), Is.True);
            if (collect) Assert.That(f.Runtime.Work.Collect(task.Id, "actor", 1, out _), Is.True);
            Assert.That(f.Items.TryRead(id, out var reserved), Is.True);
            Assert.That(reserved.Reserved, Is.True);
            Assert.That(f.Runtime.Commands.TryCancelEquipOrder("actor", out _), Is.True);
            Assert.That(f.Items.TryRead(id, out var item), Is.True);
            Assert.That(item.Container, Is.EqualTo(collect ? "bag" : "stock"));
            Assert.That(item.Reserved, Is.False);
            Assert.That(f.Stock.Total + f.Bag.Total, Is.EqualTo(1));
            Assert.That(f.Runtime.Query.ReadLoadout("actor"), Is.Empty);
            Assert.That(f.Logs, Is.Empty);
            Assert.That(f.Items.TryReserve(id, "other-owner", null, out var claim), Is.True);
            Assert.That(claim.Release(), Is.True);
        }

        [Test]
        public void AdvanceWear_AttachmentLostAfterCollection_RejectsCompletionWithoutLog()
        {
            var f = new Fixture(Clothing("shirt", "middle", 1));
            var id = f.Create("shirt");
            Assert.That(f.Runtime.Commands.TryRequestEquip("actor", id, out _), Is.True);
            Assert.That(f.Runtime.Work.TryReadTask("actor", out var task), Is.True);
            Assert.That(f.Runtime.Work.Collect(task.Id, "actor", 1, out _), Is.True);
            f.Body.Functional = false;
            Assert.That(f.Runtime.Work.AdvanceWear(task.Id, "actor", 1, out var completed, out var reason), Is.False);
            Assert.That(completed, Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(f.Runtime.Query.ReadLoadout("actor"), Is.Empty);
            Assert.That(f.Logs, Is.Empty);
            Assert.That(f.Items.TryRead(id, out var item), Is.True);
            Assert.That(item.Container, Is.EqualTo("bag"));
            Assert.That(item.Reserved, Is.True);
            Assert.That(f.Runtime.Commands.TryCancelEquipOrder("actor", out _), Is.True);
        }

        [Test]
        public void Restore_EquippedAndPendingItemsKeepIdentity_CompletionLogsOnce()
        {
            var definitions = new[] { Clothing("shirt", "middle", 1), Clothing("armor", "outer", 2) };
            var original = new Fixture(definitions);
            var shirt = original.Create("shirt");
            original.Equip(shirt);
            var armor = original.Create("armor");
            Assert.That(original.Runtime.Commands.TryRequestEquip("actor", armor, out _), Is.True);
            var stockSave = original.Items.Capture();
            var equipmentSave = original.Runtime.Capture();
            var restored = new Fixture(definitions);
            restored.Items.Restore(stockSave);
            restored.Runtime.Restore(equipmentSave);
            Assert.That(restored.Logs, Is.Empty);
            Assert.That(restored.Runtime.Query.ReadLoadout("actor")[0].Instance, Is.EqualTo(shirt));
            Assert.That(restored.Runtime.Work.TryReadTask("actor", out var task), Is.True);
            Assert.That(task.Instance, Is.EqualTo(armor));
            Assert.That(restored.Runtime.Work.Collect(task.Id, "actor", 1, out _), Is.True);
            Assert.That(restored.Runtime.Work.AdvanceWear(task.Id, "actor", 1, out var done, out _), Is.True);
            Assert.That(done, Is.True);
            Assert.That(restored.Runtime.Work.AdvanceWear(task.Id, "actor", 1, out done, out _), Is.False);
            Assert.That(done, Is.False);
            Assert.That(restored.Logs.Count, Is.EqualTo(1));
            Assert.That(restored.Runtime.Query.ReadLoadout("actor")[1].Instance, Is.EqualTo(armor));
            Assert.That(restored.Stock.Total, Is.Zero);
            Assert.That(restored.Bag.IndividualCount, Is.EqualTo(2));
            Assert.That(restored.Items.TryRead(shirt, out var shirtItem), Is.True);
            Assert.That(shirtItem.Reserved, Is.True);
        }

        [Test]
        public void Armor_CoveredTorsoReducesInjuryAndWears_UncoveredHandDoesNot()
        {
            var f = new Fixture(Clothing("armor", "outer", 2, EquipmentFeatures.Armor(0.5, 0.2)));
            var id = f.Create("armor");
            f.Equip(id);
            Assert.That(f.Runtime.Protection.ResolveInjury("actor", "left", 0.4), Is.EqualTo(0.4));
            Assert.That(f.Items.TryRead(id, out var untouched), Is.True);
            Assert.That(untouched.Condition, Is.EqualTo(1));
            Assert.That(f.Runtime.Protection.ResolveInjury("actor", "chest", 0.4), Is.EqualTo(0.2).Within(1e-12));
            Assert.That(f.Items.TryRead(id, out var struck), Is.True);
            Assert.That(struck.Condition, Is.EqualTo(0.92).Within(1e-12));
            Assert.That(f.Runtime.Query.ReadLoadout("actor")[0].Condition, Is.EqualTo(struck.Condition));
        }

        [Test]
        public void HeatProtectionUsesActualCoverageLayersAndCondition()
        {
            var f = new Fixture(Clothing("inner-fire", "inner", 0, EquipmentFeatures.FireProtection(.5)),
                Clothing("outer-fire", "outer", 2, EquipmentFeatures.FireProtection(.5)));
            var inner = f.Create("inner-fire");
            var outer = f.Create("outer-fire");
            f.Equip(inner);
            f.Equip(outer);
            Assert.That(f.Runtime.Query.ReadLoadout("actor").Count, Is.EqualTo(2));
            Assert.That(f.Runtime.Protection, Is.InstanceOf<IBodyHeatProtection>());
            var heat = (IBodyHeatProtection)f.Runtime.Protection;
            Assert.That(heat.ResolveBurn("actor", "chest", 20), Is.EqualTo(5).Within(1e-12));
            Assert.That(heat.ResolveBurn("actor", "left", 20), Is.EqualTo(20));
            Assert.That(heat.ResolveBurn("actor", "right", 20), Is.EqualTo(20));

            Assert.That(f.Items.TryWear(outer, .5), Is.True);
            Assert.That(heat.ResolveBurn("actor", "chest", 20), Is.EqualTo(7.5).Within(1e-12));
            Assert.That(f.Items.TryWear(inner, .5), Is.True);
            Assert.That(f.Items.TryRead(inner, out var innerBefore), Is.True);
            Assert.That(f.Items.TryRead(outer, out var outerBefore), Is.True);
            Assert.That(innerBefore.Condition, Is.EqualTo(.5));
            Assert.That(outerBefore.Condition, Is.EqualTo(.5));
            long revision = f.Items.Revision;
            for (int i = 0; i < 3; i++)
                Assert.That(heat.ResolveBurn("actor", "chest", 20), Is.EqualTo(11.25).Within(1e-12));
            Assert.Throws<ArgumentOutOfRangeException>(() => heat.ResolveBurn("actor", "chest", -1));
            Assert.Throws<ArgumentOutOfRangeException>(() => heat.ResolveBurn("actor", "chest", double.NaN));
            Assert.That(f.Items.TryRead(inner, out var innerAfter), Is.True);
            Assert.That(f.Items.TryRead(outer, out var outerAfter), Is.True);
            Assert.That(innerAfter.Condition, Is.EqualTo(innerBefore.Condition));
            Assert.That(outerAfter.Condition, Is.EqualTo(outerBefore.Condition));
            Assert.That(f.Items.Revision, Is.EqualTo(revision), "Burn protection must not wear the physical equipment.");

            Assert.That(f.Items.TryWear(outer, .5), Is.True);
            Assert.That(heat.ResolveBurn("actor", "chest", 20), Is.EqualTo(15).Within(1e-12));
            Assert.That(f.Items.TryWear(inner, .5), Is.True);
            Assert.That(heat.ResolveBurn("actor", "chest", 20), Is.EqualTo(20));

            var cold = new Fixture(Clothing("cold-coat", "outer", 2, EquipmentFeatures.Thermal(40)));
            cold.Equip(cold.Create("cold-coat"));
            Assert.That(cold.Runtime.Query.ReadWarmth("actor"), Is.EqualTo(40));
            Assert.That(((IBodyHeatProtection)cold.Runtime.Protection).ResolveBurn("actor", "chest", 20), Is.EqualTo(20));
        }

        [Test]
        public void Configure_InvalidLaterDefinitionDoesNotPublishOrRetainEarlierDefinitions()
        {
            var items = new ItemInstances(_ => true);
            items.RegisterContainer("bag", new StockInventory(3, requiresIdentity: _ => true));
            var runtime = new EquipmentRuntime(items, new Body(), _ => "bag", () => true, null);
            var shirt = Clothing("shirt", "middle", 1);
            var duplicateItem = new EquipmentDefinition("other-id", "shirt", "other shirt", new EquipmentLayer("outer", 2),
                new[] { new EquipmentMountRequirement("torso") }, Array.Empty<string>(), Array.Empty<EquipmentFeature>());
            Assert.Throws<ArgumentException>(() => runtime.Configure(new[] { shirt, duplicateItem }));
            Assert.That(runtime.Query.Definitions, Is.Empty);
            Assert.DoesNotThrow(() => runtime.Configure(new[] { shirt }));
            Assert.That(items.TryCreate("bag", "shirt", out var id), Is.True);
            Assert.That(runtime.Query.EvaluateEquip("actor", id).Allowed, Is.True);
        }

        [TestCase("duplicate-instance")]
        [TestCase("invalid-equipped-row")]
        [TestCase("invalid-work-row")]
        [TestCase("conflicting-layer")]
        public void Restore_MalformedLaterEntryRejectsWholeCheckpoint_WithoutPartialLoadout(string invalid)
        {
            var shirt = Clothing("shirt", "middle", 1);
            var armor = Clothing("armor", "outer", 2);
            var original = new Fixture(shirt, armor);
            var shirtId = original.Create("shirt");
            var armorId = original.Create("armor");
            original.Equip(shirtId);
            original.Equip(armorId);
            var stockSave = original.Items.Capture();
            var checkpoint = original.Runtime.Capture();
            if (invalid == "duplicate-instance") checkpoint.equipped[1] = checkpoint.equipped[0];
            if (invalid == "invalid-equipped-row") checkpoint.equipped[1] = null;
            if (invalid == "invalid-work-row")
                checkpoint.work = new[] { new SavedEquipmentWork { id = checkpoint.sequence, actor = "actor", instance = "missing" } };
            if (invalid == "conflicting-layer") armor = Clothing("armor", "middle", 1);
            var restored = new Fixture(shirt, armor);
            restored.Items.Restore(stockSave);
            var revision = restored.Runtime.Query.Revision;

            Assert.Throws<ArgumentException>(() => restored.Runtime.Restore(checkpoint));
            Assert.That(restored.Runtime.Query.ReadLoadout("actor"), Is.Empty);
            Assert.That(restored.Runtime.Work.TryReadTask("actor", out _), Is.False);
            Assert.That(restored.Runtime.Capture().equipped, Is.Empty);
            Assert.That(restored.Runtime.Query.Revision, Is.EqualTo(revision));
            Assert.That(restored.Logs, Is.Empty);
            Assert.That(restored.Bag.IndividualCount, Is.EqualTo(2));
            Assert.That(restored.Stock.Total, Is.Zero);
            foreach (var id in new[] { shirtId, armorId })
            {
                Assert.That(restored.Items.TryRead(id, out var item), Is.True);
                Assert.That(item.Container, Is.EqualTo("bag"));
                Assert.That(item.Reserved, Is.True);
            }
        }
    }
}
