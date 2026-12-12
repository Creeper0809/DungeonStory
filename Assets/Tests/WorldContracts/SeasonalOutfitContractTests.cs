using System;
using System.Linq;
using DungeonStory.World.Equipment;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed partial class EquipmentPolicyContractTests
    {
        [Test]
        public void SeasonalOutfit_PreservesOccupiedLayerUntilTheReplacementIsCollectedAndWorn()
        {
            var policy = new EquipmentPolicyDefinition("climate", "Seasonal clothes", .5,
                new EquipmentPolicyRule("Mild weather", new EquipmentPolicyCondition(EquipmentDuty.Any, minimumTemperature: 0), "shirt"),
                new EquipmentPolicyRule("Frost", new EquipmentPolicyCondition(EquipmentDuty.Any, maximumTemperature: 0), "coat"));
            var f = new Fixture(new[] { policy });
            double temperature = 20;
            f.Runtime.BindOutfitContext(_ => new EquipmentOutfitContext(false, temperature));
            string shirt = f.Create("shirt");
            f.Assign(policy.Id);
            f.Finish(f.Begin());
            Assert.That(f.Runtime.Query.ReadLoadout(A).Single().Instance, Is.EqualTo(shirt));

            temperature = -5;
            Assert.That(f.Runtime.Work.HasWork(A), Is.False, "No winter coat exists. Keep the shirt on.");
            Assert.That(f.Runtime.Query.ReadLoadout(A).Single().Instance, Is.EqualTo(shirt));
            string coat = f.Create("coat");
            var pickup = f.Begin();
            Assert.That(pickup.Instance, Is.EqualTo(coat));
            Assert.That(f.Read(coat).Container, Is.EqualTo(Stock));
            Assert.That(f.Runtime.Work.Collect(pickup.Id, A, 1, out var reason), Is.True, reason);
            Assert.That(f.Read(coat).Container, Is.EqualTo(Bag(A)));
            Assert.That(f.Runtime.Query.ReadLoadout(A).Single().Instance, Is.EqualTo(shirt));
            Assert.That(f.Runtime.Work.AdvanceWear(pickup.Id, A, 1, out var done, out reason), Is.True, reason);
            Assert.That(done, Is.True);
            Assert.That(f.Runtime.Query.ReadLoadout(A).Single().Instance, Is.EqualTo(coat));
            var sendBack = f.Begin();
            Assert.That(sendBack.Kind, Is.EqualTo(EquipmentTaskKind.Return));
            Assert.That(sendBack.Instance, Is.EqualTo(shirt));
            f.Finish(sendBack);
            Assert.That(f.Read(shirt).Container, Is.EqualTo(Stock));
            Assert.That(f.Runtime.Work.HasWork(A), Is.False);

            temperature = 28;
            var summer = f.Begin();
            Assert.That(summer.Instance, Is.EqualTo(shirt), "Only the temperature changed.");
            f.Finish(summer);
            f.Finish(f.Begin());
            Assert.That(f.Runtime.Query.ReadLoadout(A).Single().Instance, Is.EqualTo(shirt));
            Assert.That(f.Read(coat).Container, Is.EqualTo(Stock));
            Assert.That(f.Runtime.Work.HasWork(A), Is.False);
        }

        [Test]
        public void SeasonalOutfit_RetainsWarClothingAndWeaponForGuardThenReturnsBothAfterFullStorageReload()
        {
            var war = new EquipmentPolicyCondition(EquipmentDuty.War);
            var policy = new EquipmentPolicyDefinition("defense", "Guard equipment", .5,
                new EquipmentPolicyRule("Body protection", war, "coat"), new EquipmentPolicyRule("Weapon", war, "sword"));
            var f = new Fixture(new[] { policy });
            bool raid = false;
            EquipmentOutfitContext Context(string _) => new EquipmentOutfitContext(raid, 20);
            f.Runtime.BindOutfitContext(Context);
            string coat = f.Create("coat"), sword = f.Create("sword");
            string[] kit = { coat, sword };
            f.Assign(policy.Id);
            Assert.That(f.Runtime.Work.HasWork(A), Is.False);
            raid = true;
            f.Finish(f.Begin());
            f.Finish(f.Begin());
            Assert.That(f.Runtime.Query.ReadLoadout(A).Select(item => item.Instance), Is.EquivalentTo(kit));
            Assert.That(f.Runtime.Commands.TrySetAlwaysArmed(A, true, out var reason), Is.True, reason);
            raid = false;
            Assert.That(f.Runtime.Work.HasWork(A), Is.False);
            Assert.That(f.Runtime.Query.ReadLoadout(A).Select(item => item.Instance), Is.EquivalentTo(kit));
            Assert.That(f.Runtime.Commands.TrySetAlwaysArmed(A, false, out reason), Is.True, reason);
            // No outfit assignment is needed to remember B's standing preference.
            Assert.That(f.Runtime.Commands.TrySetAlwaysArmed(B, true, out reason), Is.True, reason);

            var filler = Enumerable.Range(0, 20).Select(_ => f.Create("supply")).ToArray();
            for (int i = 0; i < kit.Length; i++)
            {
                var removal = f.Begin();
                Assert.That(removal.Kind, Is.EqualTo(EquipmentTaskKind.Unequip));
                f.Finish(removal);
                Assert.That(f.Read(removal.Instance).Container, Is.EqualTo(Bag(A)));
                Assert.That(f.Read(removal.Instance).Reserved, Is.False);
            }
            Assert.That(f.Runtime.Query.ReadLoadout(A), Is.Empty);
            Assert.That(f.Runtime.Work.HasWork(A), Is.False, "There is nowhere to deliver either physical item.");
            Assert.That(f.Runtime.Capture().returns.Select(row => row.instance), Is.EquivalentTo(kit));

            f = f.Reload();
            f.Runtime.BindOutfitContext(Context);
            Assert.That(f.Runtime.Query.IsAlwaysArmed(B), Is.True);
            Assert.That(f.Runtime.Query.IsAlwaysArmed(A), Is.False);
            Assert.That(f.Runtime.Work.HasWork(A), Is.False);
            Assert.That(f.Runtime.Capture().returns.Select(row => row.instance), Is.EquivalentTo(kit));
            foreach (var supply in filler.Take(kit.Length))
            {
                Assert.That(f.Items.TryReserve(supply, "consume supply", null, out var claim), Is.True);
                Assert.That(claim.TryConsumeIf(() => true), Is.True);
                var delivery = f.Begin();
                Assert.That(delivery.Kind, Is.EqualTo(EquipmentTaskKind.Return));
                Assert.That(kit, Does.Contain(delivery.Instance));
                f.Finish(delivery);
            }
            foreach (var id in kit)
            {
                Assert.That(f.Read(id).Container, Is.EqualTo(Stock));
                Assert.That(f.Read(id).Reserved, Is.False);
            }
            Assert.That(f.Runtime.Capture().returns, Is.Empty);
        }

        [Test]
        public void SeasonalOutfit_RejectsInvalidTemperatureAndDuplicateGuardPreference()
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => new EquipmentOutfitContext(false, double.NaN));
            Assert.Throws<ArgumentException>(() => new EquipmentPolicyCondition(EquipmentDuty.Peace, 12, 12));
            var f = new Fixture(new[] { Policy("work", "shirt") });
            var checkpoint = f.Runtime.Capture();
            checkpoint.alwaysArmed = new[] { A, A };
            Assert.Throws<ArgumentException>(() => f.Runtime.Restore(checkpoint));
            Assert.That(f.Runtime.Query.IsAlwaysArmed(A), Is.False);
            checkpoint.alwaysArmed = null;
            Assert.DoesNotThrow(() => f.Runtime.Restore(checkpoint));
            Assert.That(f.Runtime.Query.IsAlwaysArmed(A), Is.False);
        }
    }
}
