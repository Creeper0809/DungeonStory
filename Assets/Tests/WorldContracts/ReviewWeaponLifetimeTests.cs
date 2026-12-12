using System;
using System.Collections.Generic;
using DungeonStory.World.Combat;
using DungeonStory.World.Equipment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Residents;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class ReviewWeaponLifetimeTests
    {
        private sealed class Hands : IBodyAttachments
        {
            public long AttachmentRevision(string actor) => 0;
            public string ReadBodyPlan(string actor) => "body";
            public bool HasAttachment(string actor, string slot, string kind) => slot == "hand" && kind == "hand";
            public bool CanUseAttachment(string actor, string slot, double minimum) => slot == "hand";
            public void CollectCompatibleAttachments(string actor, string kind, double minimum, List<BodyAttachmentPoint> output)
            { output.Clear(); if (kind == "hand") output.Add(new BodyAttachmentPoint("hand", 1)); }
        }
        private sealed class World : IWeaponWorld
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
        private sealed class Fixture
        {
            internal readonly ItemInstances Items = new(item => item == "weapon");
            internal readonly EquipmentRuntime Equipment;
            internal static string Bag(string actor) => "review-bag:" + actor;
            internal Fixture()
            {
                foreach (var actor in new[] { "a", "b" })
                    Items.RegisterContainer(Bag(actor), new StockInventory(10, requiresIdentity: item => item == "weapon"));
                Equipment = new EquipmentRuntime(Items, new Hands(), Bag, () => true, null);
                var spec = new WeaponSpec("blade", new[] { new WeaponVerb(WeaponAttackKind.Melee, WeaponDamageKind.Slash, 10, 1, 1, 0) },
                    new[] { new WeaponRangeProfile(WeaponRangeBand.Contact, 1, 1) }, 1, Array.Empty<AmmunitionSpec>(), 0, 0,
                    WeaponModes.Aimed, false, 0, 0, 0, 100, new WeaponMaterialSpec("iron", 1, 1, 1, 1, 1));
                Equipment.Configure(new[] { new EquipmentDefinition("blade", "weapon", "Blade", new EquipmentLayer("held", 1),
                    new[] { new EquipmentMountRequirement("hand") }, Array.Empty<string>(), new[] { EquipmentFeatures.CombatWeapon(spec) }) });
                Equipment.BindWeapons(new World());
            }
            internal string TransferUsedWeapon()
            {
                Assert.That(Items.TryCreate(Bag("a"), "weapon", out var id), Is.True);
                Assert.That(Equipment.TryWearInitial("a", id, out var reason), Is.True, reason);
                Assert.That(Equipment.Commands.TrySelectWeaponMode("a", WeaponFireMode.Aimed, 0, out reason), Is.True, reason);
                Equipment.AdvanceWeapons(.1);
                Equipment.WeaponUse.AdvanceWeapon(new WeaponEngagement("a", "target", "home", 0, 0, 1, 0, true), .1);
                Assert.That(Equipment.Capture().weapons[0].cooldown, Is.GreaterThan(0));
                Assert.That(Equipment.Commands.TryUnequip("a", id, out reason), Is.True, reason);
                Assert.That(Items.TryReserve(id, "handover", Bag("b"), out var transfer), Is.True);
                Assert.That(transfer.TransferTo(Bag("b")), Is.True);
                Assert.That(transfer.Release(), Is.True);
                Assert.That(Equipment.Capture().weapons[0].actor, Is.EqualTo("a"));
                return id;
            }
            internal Fixture Reload()
            {
                var next = new Fixture();
                next.Items.Restore(JsonUtility.FromJson<ItemSave>(JsonUtility.ToJson(new ItemSave { items = Items.Capture() })).items);
                next.Equipment.Restore(JsonUtility.FromJson<EquipmentCheckpoint>(JsonUtility.ToJson(Equipment.Capture())));
                return next;
            }
        }
        [Serializable] private sealed class ItemSave { public SavedItemInstance[] items; }

        [Test] public void DepartingCurrentHolder_RemovesPriorUsersWeaponState_AndRestores()
        {
            var f = new Fixture(); var id = f.TransferUsedWeapon();
            Assert.That(f.Equipment.CanEndActor("b"), Is.True);
            f.Equipment.EndActor("b");
            Assert.That(f.Items.TryRead(id, out _), Is.False);
            Assert.That(f.Equipment.Capture().weapons, Is.Empty);
            Assert.DoesNotThrow(() => f.Reload());
        }
        [Test] public void DepartingPriorUser_PreservesTransferredPhysicalWeapon_AndRestores()
        {
            var f = new Fixture(); var id = f.TransferUsedWeapon();
            f.Equipment.EndActor("a");
            Assert.That(f.Items.TryRead(id, out var item), Is.True);
            Assert.That(item.Container, Is.EqualTo(Fixture.Bag("b")));
            Assert.That(f.Equipment.Capture().weapons.Length, Is.EqualTo(1));
            var restored = f.Reload();
            Assert.That(restored.Equipment.TryWearInitial("b", id, out var reason), Is.True, reason);
            Assert.That(restored.Equipment.Query.TryReadWeapon("b", out var weapon), Is.True);
            Assert.That(weapon.Instance, Is.EqualTo(id));
        }
        [Test] public void ExternalReservation_RejectsDepartureWithoutRemovingWeaponState()
        {
            var f = new Fixture(); var id = f.TransferUsedWeapon();
            Assert.That(f.Items.TryReserve(id, "external-job", null, out var claim), Is.True);
            Assert.That(f.Equipment.CanEndActor("b"), Is.False);
            Assert.Throws<InvalidOperationException>(() => f.Equipment.EndActor("b"));
            Assert.That(f.Items.TryRead(id, out var item) && item.Reserved, Is.True);
            Assert.That(f.Equipment.Capture().weapons.Length, Is.EqualTo(1));
            Assert.That(claim.Release(), Is.True);
            f.Equipment.EndActor("b");
            Assert.That(f.Equipment.Capture().weapons, Is.Empty);
        }
        [Test] public void UnrelatedDeparture_PreservesActiveWeaponCooldown()
        {
            var f = new Fixture(); var id = f.TransferUsedWeapon();
            Assert.That(f.Equipment.TryWearInitial("b", id, out var reason), Is.True, reason);
            f.Equipment.AdvanceWeapons(.1);
            f.Equipment.WeaponUse.AdvanceWeapon(new WeaponEngagement("b", "target", "home", 0, 0, 1, 0, true), .1);
            var before = f.Equipment.Capture().weapons[0];
            Assert.That(before.cooldown, Is.GreaterThan(0));
            f.Equipment.EndActor("a");
            var after = f.Equipment.Capture().weapons[0];
            Assert.That(after.instance, Is.EqualTo(id));
            Assert.That(after.cooldown, Is.EqualTo(before.cooldown));
            Assert.That(after.actor, Is.EqualTo("b"));
            f.Equipment.AdvanceWeapons(.1);
            Assert.That(f.Equipment.Capture().weapons[0].cooldown, Is.LessThan(after.cooldown));
        }
    }
}
