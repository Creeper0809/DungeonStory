using System;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;

namespace DungeonStory.Tests.WorldContracts
{
    public static class EquipmentWalkingWorldContractTests
    {
        private const string Actor = EquipmentWorldTests.Actor, Other = EquipmentWorldTests.Other;
        private const string Armor = "equipment-item:armor:cuirass";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        public static void Verify()
        {
            WornAndRemovedArmorImmediatelyChangesThePublicWorkerSpeedWithoutABodyTick();
            ActualResidentEquipmentWorkInvalidatesTheWarmedSpeedAndJsonKeepsTheResult();
        }

        private static double Speed(GridWorld world, string actor = Actor)
        {
            Assert.That(world.Construction.Workforce.TryReadWorker(actor, out var worker), Is.True);
            return worker.WalkingCellsPerSecond;
        }
        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var restored, out var reason), Is.True, reason);
            return restored;
        }

        [Test]
        public static void WornAndRemovedArmorImmediatelyChangesThePublicWorkerSpeedWithoutABodyTick()
        {
            var world = EquipmentWorldTests.Create();
            double original = Speed(world), unrelated = Speed(world, Other);
            long body = world.Bodies.AttachmentRevision(Actor), injury = world.Bodies.InjuryRevision(Actor);
            Assert.That(original, Is.GreaterThan(0));
            // The public initial-gear command commits the same real wearing operation synchronously.
            // No world/physiology tick occurs between warming and observing this cache.
            Assert.That(world.TryGrantStartingEquipmentForSetup(Actor, new[] { Armor }), Is.True);
            string id = world.EquipmentQuery.ReadLoadout(Actor).Single().Instance;
            Assert.That(Speed(world), Is.EqualTo(original * .8).Within(1e-8));
            Assert.That(Speed(world, Other), Is.EqualTo(unrelated).Within(1e-8));
            Assert.That(world.Bodies.AttachmentRevision(Actor), Is.EqualTo(body));
            Assert.That(world.Bodies.InjuryRevision(Actor), Is.EqualTo(injury));
            Assert.That(world.Equipment.TryUnequip(Actor, id, out var reason), Is.True, reason);
            Assert.That(Speed(world), Is.EqualTo(original).Within(1e-8));
            Assert.That(world.Bodies.AttachmentRevision(Actor), Is.EqualTo(body));
            Assert.That(world.Bodies.InjuryRevision(Actor), Is.EqualTo(injury));
            world = Reload(world);
            Assert.That(Speed(world), Is.EqualTo(original).Within(1e-8));
        }

        [Test]
        public static void ActualResidentEquipmentWorkInvalidatesTheWarmedSpeedAndJsonKeepsTheResult()
        {
            var world = EquipmentWorldTests.Create();
            double original = Speed(world);
            long body = world.Bodies.AttachmentRevision(Actor), injury = world.Bodies.InjuryRevision(Actor);
            Assert.That(world.TryCreateIndividualItemForSetup(EquipmentWorldTests.Storage, Armor, out string id), Is.True);
            Assert.That(world.Equipment.TryRequestEquip(Actor, id, out var reason), Is.True, reason);
            bool collected = false;
            for (int i = 0; i < 600 && !world.EquipmentQuery.ReadLoadout(Actor).Any(worn => worn.Instance == id); i++)
            {
                world.Tick(.1, Ambient);
                collected |= world.IndividualItems.TryRead(id, out var physical) && physical.Container == DungeonStory.World.Inventory.IndividualContainerKey.Character(Actor);
            }
            Assert.That(collected, Is.True, "The actual resident must collect and wear the same individual armor.");
            Assert.That(world.EquipmentQuery.ReadLoadout(Actor).Any(worn => worn.Instance == id), Is.True);
            Assert.That(world.Bodies.AttachmentRevision(Actor), Is.EqualTo(body));
            Assert.That(world.Bodies.InjuryRevision(Actor), Is.EqualTo(injury));
            Assert.That(Speed(world), Is.EqualTo(original * .8).Within(1e-8));
            world = Reload(world);
            Assert.That(Speed(world), Is.EqualTo(original * .8).Within(1e-8));
            Assert.That(world.Equipment.TryUnequip(Actor, id, out reason), Is.True, reason);
            Assert.That(Speed(world), Is.EqualTo(original).Within(1e-8));
            world = Reload(world);
            Assert.That(Speed(world), Is.EqualTo(original).Within(1e-8));
            Assert.That(ResidentNeedTests.Save(world).itemInstances.Count(row => row.id == id), Is.EqualTo(1));
        }
    }
}
