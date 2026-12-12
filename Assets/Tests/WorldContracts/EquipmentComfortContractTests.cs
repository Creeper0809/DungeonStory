using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Equipment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class EquipmentComfortContractTests
    {
        private const string Sleep = "recovery:test-sleep";
        private sealed class Body : IBodyAttachments
        {
            public long AttachmentRevision(string actor) => 0;
            public string ReadBodyPlan(string actor) => "test-body";
            public bool HasAttachment(string actor, string slot, string kind) => slot == "chest" && kind == "torso";
            public bool CanUseAttachment(string actor, string slot, double minimumFunction) => slot == "chest" && minimumFunction <= 1;
            public void CollectCompatibleAttachments(string actor, string kind, double minimumFunction, List<BodyAttachmentPoint> output)
            {
                output.Clear();
                if (kind == "torso" && minimumFunction <= 1) output.Add(new BodyAttachmentPoint("chest", 1));
            }
        }

        private static EquipmentRuntime Create(out ItemInstances items, params EquipmentDefinition[] definitions)
        {
            items = new ItemInstances(_ => true);
            items.RegisterContainer("bag", new StockInventory(20, requiresIdentity: _ => true));
            var equipment = new EquipmentRuntime(items, new Body(), _ => "bag", () => true, null);
            equipment.Configure(definitions);
            return equipment;
        }
        private static EquipmentDefinition Clothing(string item, string layer, EquipmentFeature feature) =>
            new(item, item, item, new EquipmentLayer(layer, 1), new[] { new EquipmentMountRequirement("torso") },
                new[] { "torso" }, new[] { feature });

        [Test]
        public void WornArmorUsesTheAuthoredRecoveryFormulaAndTemperatureThenUnequipClearsTheEffect()
        {
            var armor = Clothing("armor", "outer", EquipmentFeatures.Lifecycle(0, .2, .15, Sleep, .25, 28, .025, .3));
            var equipment = Create(out var items, armor);
            Assert.That(equipment.ReadRecoveryMultiplier("actor", Sleep, 32), Is.EqualTo(1));
            Assert.That(equipment.TryGrantInitial("actor", new[] { "armor" }), Is.True);
            string id = equipment.Query.ReadLoadout("actor").Single().Instance;
            Assert.That(equipment.ReadEncumbrance("actor"), Is.EqualTo(.2));
            Assert.That(equipment.ReadReceptionPenalty("actor"), Is.EqualTo(.15));
            Assert.That(equipment.ReadHeatPenalty("actor", 28), Is.Zero);
            Assert.That(equipment.ReadHeatPenalty("actor", 32), Is.EqualTo(.1).Within(1e-9));
            Assert.That(equipment.ReadHeatPenalty("actor", 100), Is.EqualTo(.3).Within(1e-9));
            Assert.That(equipment.ReadRecoveryMultiplier("actor", Sleep, 32), Is.EqualTo(.675).Within(1e-9));
            Assert.That(equipment.ReadRecoveryMultiplier("actor", "recovery:drink", 32), Is.EqualTo(1), "A sleep modifier cannot change other need progression or consumption formulas.");
            Assert.That(equipment.Commands.TryUnequip("actor", id, out var reason), Is.True, reason);
            Assert.That(equipment.ReadRecoveryMultiplier("actor", Sleep, 32), Is.EqualTo(1));
            Assert.That(equipment.ReadReceptionPenalty("actor"), Is.Zero);
            Assert.That(equipment.HasHeatSensitivity("actor"), Is.False);
            Assert.That(items.TryRead(id, out var physical), Is.True);
            Assert.That(physical.Condition, Is.EqualTo(1));
            Assert.That(physical.Container, Is.EqualTo("bag"));
        }

        [Test]
        public void OverlappingArmorUsesTheWorstActivePenaltyAndBrokenEquipmentStopsContributing()
        {
            var armor = Clothing("armor", "outer", EquipmentFeatures.Lifecycle(0, .2, .15, Sleep, .25, 28, .025, .3));
            var helmet = Clothing("helmet", "head", EquipmentFeatures.Lifecycle(0, .04, .03, Sleep, .08, 28, .01, .1));
            var equipment = Create(out var items, armor, helmet);
            Assert.That(equipment.TryGrantInitial("actor", new[] { "armor", "helmet" }), Is.True);
            Assert.That(equipment.ReadRecoveryMultiplier("actor", Sleep, 32), Is.EqualTo(.675).Within(1e-9));
            string heavy = equipment.Query.ReadLoadout("actor").Single(row => row.Definition.Item == "armor").Instance;
            Assert.That(items.TryWear(heavy, 1), Is.True);
            Assert.That(equipment.ReadReceptionPenalty("actor"), Is.EqualTo(.03));
            Assert.That(equipment.ReadHeatPenalty("actor", 32), Is.EqualTo(.04).Within(1e-9));
            Assert.That(equipment.ReadRecoveryMultiplier("actor", Sleep, 32), Is.EqualTo(.92 * .96).Within(1e-9));
            Assert.That(items.TryRead(heavy, out var broken), Is.True, "A broken real item is retained for repair/recycling.");
            Assert.That(broken.Condition, Is.Zero);
            Assert.Throws<ArgumentException>(() => EquipmentFeatures.Lifecycle(0, 0, sleepPenalty: .1));
            Assert.Throws<ArgumentOutOfRangeException>(() => equipment.ReadHeatPenalty("actor", double.NaN));
        }
    }
}
