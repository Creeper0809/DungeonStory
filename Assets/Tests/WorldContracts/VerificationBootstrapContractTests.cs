using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Inventory;
using DungeonStory.World.Runtime;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class VerificationBootstrapContractTests
    {
        [Test]
        public static void StartingEquipmentUsesPhysicalOwnerAndRejectsPartialOrDuplicateGrant()
        {
            var world = EquipmentWorldTests.CreateWithBounds(width: 32, height: 8, storageDefinition: "warehouse");
            Assert.That(world.TryGrantStartingEquipmentForSetup(EquipmentWorldTests.Actor,
                new[] { EquipmentWorldTests.Shirt, "missing:equipment" }), Is.False);
            Assert.That(world.EquipmentQuery.ReadLoadout(EquipmentWorldTests.Actor), Is.Empty);
            var items = new List<ItemInstanceView>(); world.IndividualItems.Collect(null, items);
            Assert.That(items, Is.Empty);
            Assert.That(world.TryGrantStartingEquipmentForSetup(EquipmentWorldTests.Actor, new[] { EquipmentWorldTests.Shirt }), Is.True);
            string id = world.EquipmentQuery.ReadLoadout(EquipmentWorldTests.Actor).Single().Instance;
            Assert.That(world.TryGrantStartingEquipmentForSetup(EquipmentWorldTests.Actor, new[] { EquipmentWorldTests.Shirt }), Is.False);
            world = EquipmentWorldTests.Reload(world);
            Assert.That(world.EquipmentQuery.ReadLoadout(EquipmentWorldTests.Actor).Single().Instance, Is.EqualTo(id));
            Assert.That(world.IndividualItems.TryRead(id, out var item), Is.True);
            Assert.That(item.Container, Is.EqualTo(IndividualContainerKey.Character(EquipmentWorldTests.Actor)));
            world.IndividualItems.Collect(null, items);
            Assert.That(items.Count, Is.EqualTo(1));
        }

        [Test]
        public static void IndividualSetupRejectsMissingStorageAndPreservesCreatedIdentityAcrossJson()
        {
            var world = EquipmentWorldTests.CreateWithBounds(width: 32, height: 8, storageDefinition: "warehouse");
            Assert.That(world.TryCreateIndividualItemForSetup("missing:storage", EquipmentWorldTests.Shirt, out var missing), Is.False);
            Assert.That(missing, Is.Null);
            var items = new List<ItemInstanceView>(); world.IndividualItems.Collect(null, items);
            Assert.That(items, Is.Empty);
            Assert.That(world.TryCreateIndividualItemForSetup(EquipmentWorldTests.Storage, EquipmentWorldTests.Shirt, out var id), Is.True);
            world = EquipmentWorldTests.Reload(world);
            Assert.That(world.IndividualItems.TryRead(id, out var item), Is.True);
            Assert.That(item.Container, Is.EqualTo(IndividualContainerKey.Facility(EquipmentWorldTests.Storage)));
            world.IndividualItems.Collect(null, items);
            Assert.That(items.Count, Is.EqualTo(1));
        }
    }
}
