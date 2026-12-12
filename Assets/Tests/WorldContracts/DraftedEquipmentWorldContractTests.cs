using System;
using System.IO;
using System.Linq;
using System.Text;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Equipment;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class DraftedEquipmentWorldContractTests
    {
        private const string Actor = "draft-outfit-worker", Storage = "draft-outfit-stock";
        private static readonly EnvironmentStepInputs Ambient = new(20, 70);
        public static void Verify()
        {
            IdleDraft_UsesTheExistingEquipmentWorkAndResumesItAcrossJsonReload();
            ExplicitTacticalMove_PreemptsPreparationThenIdleDraftResumesTheSameOutfit();
        }
        private static GridWorld Create(out string[] warItems)
        {
            var world = PatronageTests.World(routine =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(routine);
                routine.FindProperty("workSeconds").floatValue = 1000000;
                routine.FindProperty("freeSeconds").floatValue = 0;
            }, height: 3);
            // This fixture must be able to carry its authored 5kg cuirass, 1.8kg helmet,
            // weapon and ordinary clothes. The needs fixture's default 4kg actor cannot.
            Assert.That(world.Construction.Workforce.TryAdd(Actor, new CellCoord(1, 0), 32), Is.True);
            Assert.That(world.Residents.TryEnroll(Actor), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup(Storage, "warehouse", new CellCoord(12, 0), 0, out var reason), Is.True, reason);
            var policy = world.EquipmentQuery.Policies.Single(row => row.Id == "outfitting-policy:workwear");
            warItems = policy.Rules.Where(rule => rule.Condition.Duty == EquipmentDuty.War).SelectMany(rule => rule.Items).Distinct().ToArray();
            Assert.That(warItems.Length, Is.GreaterThan(0));
            foreach (string item in policy.Rules.SelectMany(rule => rule.Items).Distinct())
                Assert.That(world.TryCreateIndividualItemForSetup(Storage, item, out _), Is.True, item);
            Assert.That(world.Equipment.TryAssignPolicy(new[] { Actor }, policy.Id, .5, out reason), Is.True, reason);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(Actor, true, out reason), Is.True, reason);
            return world;
        }
        private static bool WearsWar(GridWorld world, string[] warItems) =>
            warItems.All(item => world.EquipmentQuery.ReadLoadout(Actor).Any(worn => worn.Definition.Item == item));
        private static void Until(GridWorld world, Func<bool> ready, string expectation)
        {
            for (int i = 0; i < 2400 && !ready(); i++) world.Tick(.1, Ambient);
            if (ready()) return;
            var detail = new StringBuilder(expectation);
            world.Construction.Workforce.TryReadWorker(Actor, out var worker);
            world.Residents.TryRead(Actor, out var resident);
            var policy = world.EquipmentQuery.ReadPolicy(Actor);
            detail.AppendLine().Append($"drafted={world.CharacterOrderQuery.IsDrafted(Actor)} cell={worker.Cell} stage={worker.Stage} activity={resident.ActivityId} action={resident.Action} care={resident.SelfCareStatus} policy={policy.PolicyId} status={policy.Status}");
            if (world.EquipmentQuery.TryReadTask(Actor, out var task))
                detail.AppendLine().Append($"task={task.Id} instance={task.Instance} source={task.Source} destination={task.Destination} kind={task.Kind} progress={task.Progress:R}");
            foreach (var worn in world.EquipmentQuery.ReadLoadout(Actor))
                detail.AppendLine().Append($"WORN {worn.Instance} {worn.Definition.Item} condition={worn.Condition:R}");
            var saved = ResidentNeedTests.Save(world);
            foreach (var physical in saved.itemInstances)
            {
                var decision = world.EquipmentQuery.EvaluateEquip(Actor, physical.id);
                detail.AppendLine().Append($"PHYSICAL {physical.id} {physical.item} condition={physical.condition:R} container={physical.container} claim={physical.reservation} eligible={decision.Allowed} reason={decision.Reason}");
            }
            string path = Path.Combine(Path.GetDirectoryName(Application.consoleLogPath),
                "draft-equipment-" + TestContext.CurrentContext.Test.Name + "-failed.json");
            File.WriteAllText(path, JsonUtility.ToJson(saved));
            TestContext.Progress.WriteLine(detail.ToString());
            Assert.That(ready(), Is.True, detail + "\nPublic checkpoint: " + path);
        }

        [Test]
        public static void IdleDraft_UsesTheExistingEquipmentWorkAndResumesItAcrossJsonReload()
        {
            var world = Create(out var warItems);
            Until(world, () => world.EquipmentQuery.TryReadTask(Actor, out var task) && task.Progress > 0 && task.Progress < .5,
                "The idle drafted actor must physically collect and start wearing through the existing equipment executor.");
            Assert.That(world.CharacterOrderQuery.IsDrafted(Actor), Is.True);
            Assert.That(world.EquipmentQuery.TryReadTask(Actor, out var before), Is.True);
            string instance = before.Instance;
            var saved = ResidentNeedTests.Save(world);
            var physical = saved.itemInstances.Single(row => row.id == instance);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            world = restored;
            Assert.That(world.CharacterOrderQuery.IsDrafted(Actor), Is.True);
            Assert.That(world.IndividualItems.TryRead(instance, out var same), Is.True);
            Assert.That(same.Condition, Is.EqualTo(physical.condition));
            Until(world, () => WearsWar(world, warItems), "An idle draft must finish the real war outfit after reload without clearing draft control.");
            Assert.That(world.CharacterOrderQuery.IsDrafted(Actor), Is.True);
            Assert.That(ResidentNeedTests.Save(world).itemInstances.Count(row => row.id == instance), Is.EqualTo(1));
            Assert.That(world.EquipmentQuery.ReadLoadout(Actor).Any(row => row.Instance == instance), Is.True);
        }

        [Test]
        public static void ExplicitTacticalMove_PreemptsPreparationThenIdleDraftResumesTheSameOutfit()
        {
            var world = Create(out var warItems);
            Until(world, () => world.EquipmentQuery.TryReadTask(Actor, out var task) && task.Progress > 0 && task.Progress < .5,
                "Equipment preparation must actually begin before the explicit move interrupts it.");
            Assert.That(world.EquipmentQuery.TryReadTask(Actor, out var interrupted), Is.True);
            string instance = interrupted.Instance;
            var target = new CellCoord(0, 0);
            Assert.That(world.CharacterOrderCommands.TryIssue(Actor, new OrderTarget("tactics", "0:0", "move"), out var reason), Is.True, reason);
            world.Tick(.1, Ambient); // The next resident decision safely hands execution to tactics.
            double? retainedProgress = world.EquipmentQuery.TryReadTask(Actor, out var retained) ? retained.Progress : null;
            bool observedMovement = false;
            for (int i = 0; i < 600; i++)
            {
                Assert.That(world.Construction.Workforce.TryReadWorker(Actor, out var worker), Is.True);
                if (worker.Cell == target && !worker.NextCell.HasValue) break;
                observedMovement |= worker.NextCell.HasValue;
                Assert.That(world.Residents.TryRead(Actor, out var resident), Is.True);
                Assert.That(resident.ActivityId, Is.EqualTo("directed-tactics"), "Explicit movement owns execution until actual arrival.");
                if (retainedProgress.HasValue && world.EquipmentQuery.TryReadTask(Actor, out retained))
                    Assert.That(retained.Progress, Is.EqualTo(retainedProgress.Value).Within(1e-9), "No parallel gear-wearing tick may run during tactical movement.");
                Assert.That(ResidentNeedTests.Save(world).itemInstances.Count(row => row.id == instance), Is.EqualTo(1));
                world.Tick(.1, Ambient);
            }
            Assert.That(observedMovement, Is.True);
            Assert.That(world.Construction.Workforce.TryReadWorker(Actor, out var arrived) && arrived.Cell == target, Is.True);
            Assert.That(world.CharacterOrderQuery.IsDrafted(Actor), Is.True);
            Until(world, () => WearsWar(world, warItems), "Only after the explicit command completes may idle draft preparation resume.");
            Assert.That(world.EquipmentQuery.ReadLoadout(Actor).Any(row => row.Instance == instance), Is.True);
            Assert.That(ResidentNeedTests.Save(world).itemInstances.Count(row => row.id == instance), Is.EqualTo(1));
        }
    }
}
