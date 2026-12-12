using System;
using System.Collections.Generic;
using DungeonStory.World.Battlefields;
using DungeonStory.World.Combat;
using DungeonStory.World.Equipment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Inventory;
using DungeonStory.World.PatronJourneys;
using DungeonStory.World.Residents;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class PublicCapabilityPortTests
    {
        [Test]
        public void WorldPorts_KeepLifecycleOwnersOutOfPlayerContracts()
        {
            var world = EquipmentWorldTests.Create();
            Assert.That(world.IndividualItems is ItemInstances, Is.False);
            Assert.That(world.PatronTraffic is PatronTravel, Is.False);
            Assert.That(world.Battlefields is BattlefieldSimulation, Is.False);
            Assert.That(world.Outfitting is ExpeditionOutfitting, Is.False);
            Assert.That(world.JourneyCare is DungeonStory.World.JourneyCare.JourneyCare, Is.False);
            Assert.That((object)world.EquipmentQuery is EquipmentRuntime, Is.False);
            Assert.That(world.EquipmentQuery is IEquipmentCommands, Is.False);
            Assert.That(world.EquipmentQuery is IEquipmentWork, Is.False);
            Assert.That(world.EquipmentQuery is IBodyProtection, Is.False);
            Assert.That(world.Equipment is IEquipmentQuery, Is.False);
            Assert.That(world.Equipment is IEquipmentWork, Is.False);
            Assert.That(world.Equipment is IBodyProtection, Is.False);

            var trips = new List<PatronTripView>();
            world.PatronTraffic.CollectTrips(trips);
            Assert.That(trips, Is.Empty);
            Assert.That(world.Battlefields.TryRead("missing", out _), Is.False);
            Assert.That(world.Battlefields.TryReadGrid("missing", out _), Is.False);
            Assert.That(world.Outfitting.IsPreparing, Is.False);
            Assert.That(world.Outfitting.View, Is.Null);
            Assert.That(world.Outfitting.TryDepart(out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(world.JourneyCare.TryCamp("missing", out reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(world.JourneyCare.TryResume("missing", out reason), Is.False);
            Assert.That(world.JourneyCare.TryRead("missing", out _), Is.False);
        }

        private sealed class Body : IBodyAttachments
        {
            public long AttachmentRevision(string actor) => 0;
            public string ReadBodyPlan(string actor) => "body";
            public bool HasAttachment(string actor, string slot, string kind) => slot == "chest" && kind == "torso";
            public bool CanUseAttachment(string actor, string slot, double minimumFunction) => slot == "chest";
            public void CollectCompatibleAttachments(string actor, string kind, double minimumFunction, List<BodyAttachmentPoint> points)
            { points.Clear(); if (kind == "torso") points.Add(new BodyAttachmentPoint("chest", 1)); }
        }

        [Test]
        public void EquipmentPorts_SeparateCapabilitiesWhileSharingActualItemAndWearState()
        {
            var items = new ItemInstances(_ => true);
            items.RegisterContainer("stock", new StockInventory(4, requiresIdentity: _ => true));
            items.RegisterContainer("bag", new StockInventory(4, requiresIdentity: _ => true));
            bool commandsAllowed = true;
            var runtime = new EquipmentRuntime(items, new Body(), _ => "bag", () => commandsAllowed, null);
            runtime.Configure(new[] { new EquipmentDefinition("armor", "armor", "Armor", new EquipmentLayer("outer", 1),
                new[] { new EquipmentMountRequirement("torso") }, new[] { "torso" },
                new[] { EquipmentFeatures.Armor(.5, .1) }, 1) });
            object query = runtime.Query, commands = runtime.Commands, work = runtime.Work, protection = runtime.Protection, armament = runtime.Armament, weaponUse = runtime.WeaponUse;
            foreach (var port in new[] { query, commands, work, protection, armament, weaponUse })
                Assert.That(port is EquipmentRuntime, Is.False);
            Assert.That(query is IEquipmentCommands || query is IEquipmentWork || query is IBodyProtection || query is ICharacterWeaponUse, Is.False);
            Assert.That(commands is IEquipmentQuery || commands is IEquipmentWork || commands is IBodyProtection || commands is ICharacterArmament, Is.False);
            Assert.That(work is IEquipmentCommands || work is IEquipmentQuery || work is IBodyProtection || work is ICharacterArmament, Is.False);
            Assert.That(protection is IEquipmentCommands || protection is IEquipmentQuery || protection is IEquipmentWork || protection is ICharacterArmament, Is.False);
            Assert.That(armament is IEquipmentCommands || armament is IEquipmentQuery || armament is IEquipmentWork || armament is IBodyProtection, Is.False);
            Assert.That(weaponUse is IWeaponCommands || weaponUse is IEquipmentQuery || weaponUse is IEquipmentWork || weaponUse is IBodyProtection, Is.False);

            Assert.That(items.TryCreate("stock", "armor", out var id), Is.True);
            Assert.That(runtime.Commands.TryRequestEquip("actor", id, out var reason), Is.True, reason);
            Assert.That(runtime.Query.TryReadTask("actor", out var task), Is.True);
            commandsAllowed = false;
            Assert.That(runtime.Commands.TryCancelEquipOrder("actor", out _), Is.False);
            Assert.That(runtime.Work.Collect(task.Id, "actor", 1, out reason), Is.True, reason);
            Assert.That(runtime.Work.AdvanceWear(task.Id, "actor", 1, out bool completed, out reason), Is.True, reason);
            Assert.That(completed, Is.True);
            Assert.That(runtime.Query.ReadLoadout("actor").Count, Is.EqualTo(1));
            Assert.That(runtime.Protection.ResolveInjury("actor", "chest", .4), Is.EqualTo(.2).Within(1e-9));
            Assert.That(items.Query.TryRead(id, out var physical), Is.True);
            Assert.That(physical.Container, Is.EqualTo("bag"));
            Assert.That(physical.Condition, Is.LessThan(1));
            var collected = new List<ItemInstanceView>();
            items.Query.Collect("bag", collected);
            Assert.That(collected.Count, Is.EqualTo(1));
            Assert.That(collected[0].Id, Is.EqualTo(id));
            commandsAllowed = true;
            Assert.That(runtime.Commands.TryUnequip("actor", id, out reason), Is.True, reason);
            Assert.That(runtime.Query.ReadLoadout("actor"), Is.Empty);
            Assert.That(items.Query.TryRead(id, out physical) && !physical.Reserved, Is.True);
        }
    }
}
