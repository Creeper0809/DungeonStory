using System;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResidentBodyTests
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";
        private const string Walking = "capacity:walking";
        private static readonly EnvironmentStepInputs Ambient = new EnvironmentStepInputs(20, 70);
        private static readonly CellData Ground = new CellData(TerrainKind.Ground, CellArea.Interior);

        public static void Verify()
        {
            InjuredCarrierSlowsWhileOtherCarrierKeepsPaceAndBothDeliver();
            SixLegsContributeAgainstTheAuthoredBaseline();
            DormantInjurySurvivesReorderedSlotsAndSeveredBranchesStayMissing();
            SingleUnpairedPartCanSupplyWalking();
            InvalidRecordsPreserveTheWorldAndVersionTenStartsHealthy();
            IndependentActorRetainsInjuryAndPositionThroughRecruitmentAndDelivery();
            MalformedIndependentActorsLeaveTheOriginalPopulationIntact();
            HumanAndInsectOrgansProvideTheFourteenFunctionalCapacities();
        }

        private static T Load<T>(string asset) where T : Object
        {
            var value = AssetDatabase.LoadAssetAtPath<T>(Folder + asset + ".asset");
            Assert.That(value, Is.Not.Null, asset);
            return value;
        }

        private static GridWorld World() => Load<WorldContentCatalogSO>("WorldCatalog").CreateWorld(37, 1, Ground);
        private static CellCoord At(int x) => new CellCoord(x, 0);

        private static double Walk(GridWorld world, string id)
        {
            Assert.That(world.Bodies.TryReadCapacity(id, Walking, out double value), Is.True, id);
            return value;
        }

        private static void Part(GridWorld world, string id, string slot, double health, bool missing = false)
        {
            Assert.That(world.Bodies.TryReadPart(id, slot, out var part), Is.True, slot);
            Assert.That(part.Health, Is.EqualTo(health).Within(1e-8), slot);
            Assert.That(part.Missing, Is.EqualTo(missing), slot);
        }

        private static ConstructionWorkerSnapshot Worker(GridWorld world, string id)
        {
            Assert.That(world.Construction.Workforce.TryReadWorker(id, out var worker), Is.True, id);
            return worker;
        }

        private static void Until(GridWorld world, Func<bool> condition, string description)
        {
            for (int i = 0; i < 700 && !condition(); i++) world.Tick(.1, Ambient);
            Assert.That(condition(), Is.True, description);
        }

        private static double Position(ConstructionWorkerSnapshot w) =>
            w.Cell.X + ((w.NextCell?.X ?? w.Cell.X) - w.Cell.X) * w.TravelFraction;

        [Test]
        public static void HumanAndInsectOrgansProvideTheFourteenFunctionalCapacities()
        {
            var world = World();
            const string human = "human", insect = "insect";
            Assert.That(world.Construction.Workforce.TryAdd(human, At(1), 4), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(insect, At(2), 4, bodyPlanId: "body:insect"), Is.True);
            string[] capacities = { "mental-maintenance", "visual-discernment", "auditory-sensing",
                "respiratory-exchange", "power-circulation", "intake-processing", "purification-processing",
                "vitality-response", "physical-power", "precision-manipulation", "walking", "communication",
                "arcane-conduction", "immune-defense" };

            void Capacity(string actor, string key, double expected)
            {
                Assert.That(world.Bodies.TryReadCapacity(actor, "capacity:" + key, out double value), Is.True, actor + "/" + key);
                Assert.That(value, Is.EqualTo(expected).Within(1e-6), actor + "/" + key);
            }

            foreach (string key in capacities)
            {
                Capacity(human, key, 1);
                Capacity(insect, key, 1);
            }

            Assert.That(world.Bodies.TryInjure(human, "brain", 6), Is.True);
            Assert.That(world.Bodies.TryInjure(insect, "brain", 4), Is.True);
            Assert.That(world.Bodies.TryInjure(human, "heart", 7), Is.True);
            Capacity(human, "arcane-conduction", .75);
            Capacity(human, "immune-defense", 1);
            Assert.That(world.Bodies.TryInjure(human, "torso", 22.5), Is.True);
            Assert.That(world.Bodies.TryInjure(insect, "torso", 16), Is.True);
            world = Restore(Save(world), world);
            foreach (string actor in new[] { human, insect })
            {
                Capacity(actor, "auditory-sensing", .675);
                Capacity(actor, "communication", .675);
                Capacity(actor, "arcane-conduction", .5);
                Capacity(actor, "immune-defense", .5);
            }

            Assert.That(world.Bodies.TryTreat(human, "brain", 6), Is.True);
            Assert.That(world.Bodies.TryTreat(human, "heart", 7), Is.True);
            Assert.That(world.Bodies.TryTreat(human, "torso", 22.5), Is.True);
            Assert.That(world.Bodies.TryTreat(insect, "brain", 4), Is.True);
            Assert.That(world.Bodies.TryTreat(insect, "torso", 16), Is.True);
            foreach (string key in new[] { "auditory-sensing", "communication", "arcane-conduction", "immune-defense" })
            {
                Capacity(human, key, 1);
                Capacity(insect, key, 1);
            }
        }

        [Test]
        public static void InjuredCarrierSlowsWhileOtherCarrierKeepsPaceAndBothDeliver()
        {
            var world = World();
            var jobs = world.Construction;
            Assert.That(jobs.TryAddSupply("depot", At(18), 12, out var error), Is.True, error);
            Assert.That(jobs.TryDepositSupply("depot", "wood", 8), Is.True);
            void Assign(string id, int from, string site, int target)
            {
                Assert.That(jobs.TryStart(site, "table", At(target), 0, out var reason), Is.True, reason);
                Assert.That(jobs.Workforce.TryAdd(id, At(from), 4), Is.True);
                Assert.That(jobs.Workforce.SetExternalDispatch(id, true), Is.True);
                Assert.That(jobs.Workforce.TryAssignSite(id, site), Is.True);
            }
            Assign("west", 17, "west-site", 2);
            Assign("east", 19, "east-site", 34);
            Until(world, () => Worker(world, "west").Bag.Count("wood") == 4 &&
                Worker(world, "east").Bag.Count("wood") == 4, "both loads collected");
            world.Tick(.4, Ambient);
            double westStart = Position(Worker(world, "west")), eastStart = Position(Worker(world, "east"));
            Assert.That(world.Bodies.TryInjure("west", "leg:left", 100), Is.True);
            Assert.That(Walk(world, "west"), Is.EqualTo(.5));
            Assert.That(Walk(world, "east"), Is.EqualTo(1));
            world.Tick(4, Ambient);
            var slowed = Worker(world, "west");
            Assert.That(westStart - Position(slowed), Is.EqualTo(4 * .625).Within(1e-5));
            Assert.That(Position(Worker(world, "east")) - eastStart, Is.EqualTo(4).Within(1e-5));
            Assert.That(slowed.SiteId, Is.EqualTo("west-site"));
            Assert.That(slowed.Bag.Count("wood"), Is.EqualTo(4));

            Assert.That(world.Bodies.TryInjure("west", "leg:right", 100), Is.True);
            Assert.That(Walk(world, "west"), Is.Zero);
            Until(world, () => Worker(world, "east").Bag.Total == 0, "healthy carrier delivered");
            var stranded = Worker(world, "west");
            Assert.That(stranded.Cell, Is.EqualTo(slowed.Cell));
            Assert.That(stranded.SiteId, Is.EqualTo("west-site"));
            Assert.That(jobs.Workforce.AssignedUnits("west-site", "wood"), Is.EqualTo(4));
            Assert.That(stranded.Bag.Count("wood"), Is.EqualTo(4));
            Assert.That(jobs.SiteSnapshots.Single(s => s.Id == "west-site").RemainingNeed("wood"), Is.EqualTo(4));
            Assert.That(jobs.SiteSnapshots.Single(s => s.Id == "east-site").Delivered.Count("wood"), Is.EqualTo(4));
            Assert.That(world.Bodies.TryTreat("west", "leg:right", 100), Is.True);
            Assert.That(Walk(world, "west"), Is.EqualTo(.5));
            Until(world, () => Worker(world, "west").Bag.Total == 0, "treated carrier delivered");
            Assert.That(jobs.SiteSnapshots.Single(s => s.Id == "west-site").Delivered.Count("wood"), Is.EqualTo(4));
            Assert.That(jobs.SupplySnapshots.Single().Inventory.Total, Is.Zero);
        }

        [Test]
        public static void SixLegsContributeAgainstTheAuthoredBaseline()
        {
            var world = World();
            var crew = world.Construction.Workforce;
            Assert.That(crew.TryAdd("bug", At(0), 4, bodyPlanId: "body:insect"), Is.True);
            Assert.That(crew.TryAdd("bad", At(1), 4, bodyPlanId: "body:unknown"), Is.False);
            Assert.That(crew.TryReadWorker("bad", out _), Is.False);
            Assert.That(Walk(world, "bug"), Is.EqualTo(1));
            foreach (string position in new[] { "front", "middle", "rear" })
                foreach (string side in new[] { "left", "right" })
                    Part(world, "bug", $"leg:{position}:{side}", 100);
            Assert.That(world.Bodies.TrySever("bug", "leg:front:left"), Is.True);
            Assert.That(world.Bodies.TrySever("bug", "leg:middle:right"), Is.True);
            Assert.That(Walk(world, "bug"), Is.EqualTo(1));
            Assert.That(world.Bodies.TryInjure("bug", "leg:rear:right", 100), Is.True);
            Assert.That(Walk(world, "bug"), Is.EqualTo(.75));
            Assert.That(world.Bodies.TryTreat("bug", "leg:rear:right", 50), Is.True);
            Assert.That(world.Bodies.TryInjure("bug", "leg:left", 10), Is.False);
            Assert.That(world.Bodies.TryInjure("bug", "leg:rear:right", double.NaN), Is.False);
            Assert.That(world.Bodies.TryReadCapacity("bug", "capacity:unknown", out _), Is.False);
            Assert.That(Walk(world, "bug"), Is.EqualTo(.875));
        }

        private static GridWorldSaveData Save(GridWorld world) =>
            JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));

        private static GridWorld Restore(GridWorldSaveData saved, GridWorld schema)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, schema, out var restored, out var reason),
                Is.True, reason);
            return restored;
        }

        [Test]
        public static void IndependentActorRetainsInjuryAndPositionThroughRecruitmentAndDelivery()
        {
            const string id = "traveller";
            var world = World();
            Assert.That(world.TrySpawnActor(id, At(2)), Is.True);
            Assert.That(world.TrySpawnActor(id, At(9)), Is.False);
            Assert.That(world.Construction.Workforce.TryAdd(id, At(9), 4), Is.False);
            Assert.That(world.Bodies.TryInjure(id, "leg:left", 50), Is.True);
            var saved = Save(world);
            Assert.That(saved.construction.workers, Is.Empty);
            Assert.That(saved.otherActors.Single().id, Is.EqualTo(id));
            var loaded = Restore(saved, world);
            Assert.That(loaded.Construction.Workforce.TryReadWorker(id, out _), Is.False);
            Assert.That(loaded.TryReadActorCell(id, out var origin), Is.True);
            Assert.That(origin, Is.EqualTo(At(2)));
            Part(loaded, id, "leg:left", 50);

            var jobs = loaded.Construction;
            Assert.That(jobs.Workforce.TryRecruit(id, 0), Is.False);
            // The injured traveller must still have room for the four-unit legacy shipment.
            Assert.That(jobs.Workforce.TryRecruit(id, 5), Is.True);
            Assert.That(jobs.Workforce.TryRecruit(id, 4), Is.False);
            Assert.That(Worker(loaded, id).Cell, Is.EqualTo(origin));
            Assert.That(Walk(loaded, id), Is.EqualTo(.75));
            Assert.That(jobs.TryAddSupply("woodpile", At(1), 4, out var error), Is.True, error);
            Assert.That(jobs.TryDepositSupply("woodpile", "wood", 4), Is.True);
            Assert.That(jobs.TryStart("table-site", "table", At(18), 0, out error), Is.True, error);
            Assert.That(jobs.Workforce.SetExternalDispatch(id, true), Is.True);
            Assert.That(jobs.Workforce.TryAssignSite(id, "table-site"), Is.True);
            Until(loaded, () => Worker(loaded, id).Bag.Count("wood") == 4 && Worker(loaded, id).Cell.X > origin.X,
                "Recruited carrier must collect the wood and advance from its original cell.");
            var carrier = Worker(loaded, id);
            Assert.That(loaded.TryReadActorCell(id, out var inTransit), Is.True);
            Assert.That(inTransit, Is.EqualTo(carrier.Cell));
            Part(loaded, id, "leg:left", 50);

            var workerSave = Save(loaded);
            Assert.That(workerSave.otherActors, Is.Empty);
            var row = workerSave.construction.workers.Single();
            Assert.That(row.id, Is.EqualTo(id));
            Assert.That(row.cell.Coordinate, Is.EqualTo(inTransit));
            Assert.That(row.body.parts.Single().slot, Is.EqualTo("leg:left"));
            // Version 12 stored position, body and cargo together on the worker.
            workerSave.version = 12;
            workerSave.otherActors = null;
            row.body.burdens = null;
            var legacy = Restore(workerSave, loaded);
            Assert.That(legacy.TryReadActorCell(id, out var restoredCell), Is.True);
            Assert.That(restoredCell, Is.EqualTo(inTransit));
            Part(legacy, id, "leg:left", 50);
            Assert.That(Worker(legacy, id).Bag.Count("wood"), Is.EqualTo(4));
            Until(legacy, () => legacy.Construction.SiteSnapshots.Single().Delivered.Count("wood") == 4,
                "Restored carrier must deliver the original load.");
            Assert.That(Worker(legacy, id).Bag.Total, Is.Zero);
            Assert.That(legacy.Construction.SupplySnapshots.Single().Inventory.Total, Is.Zero);
        }

        [Test]
        public static void MalformedIndependentActorsLeaveTheOriginalPopulationIntact()
        {
            const string id = "visitor", worker = "builder";
            var world = World();
            Assert.That(world.TrySpawnActor(id, At(4)), Is.True);
            Assert.That(world.Bodies.TryInjure(id, "arm:right", 5), Is.True);
            Assert.That(world.Construction.Workforce.TryAdd(worker, At(2), 4), Is.True);
            void Reject(Action<GridWorldSaveData> corrupt)
            {
                var save = Save(world);
                corrupt(save);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var rejected, out var reason), Is.False);
                Assert.That(rejected, Is.Null);
                Assert.That(reason, Is.Not.Null.And.Not.Empty);
            }
            Reject(save => save.otherActors = null);
            Reject(save =>
            {
                var row = save.otherActors.Single();
                save.otherActors = new[] { row, row };
            });
            Reject(save => save.otherActors.Single().id = worker);
            Reject(save => save.otherActors.Single().cell = new SavedCell(At(37)));
            Reject(save => save.otherActors.Single().body.planId = "body:unknown");
            Assert.That(world.TryReadActorCell(id, out var cell), Is.True);
            Assert.That(cell, Is.EqualTo(At(4)));
            Assert.That(world.Bodies.TryReadPart(id, "arm:right", out var arm), Is.True);
            Assert.That(arm.Health, Is.EqualTo(arm.MaxHealth - 5));
            Assert.That(world.Construction.Workforce.TryReadWorker(id, out _), Is.False);
            Assert.That(Worker(world, worker).Cell, Is.EqualTo(At(2)));
        }

        // Apply the same serialized fields as an Inspector edit, keeping all project assets untouched.
        private static GridWorld EditedHumanPlan(string slotToCopy, Action<SerializedObject, SerializedObject> edit, bool additionalSpecies = false)
        {
            var catalog = Object.Instantiate(Load<WorldContentCatalogSO>("WorldCatalog"));
            var original = Load<BodyPlanSO>("Human body");
            var plan = Object.Instantiate(original);
            BodySlotSO extra = null;
            try
            {
                using var edited = new SerializedObject(plan);
                var slots = edited.FindProperty("slots");
                for (int i = 0; i < slots.arraySize; i++)
                {
                    var slot = (BodySlotSO)slots.GetArrayElementAtIndex(i).objectReferenceValue;
                    using var identity = new SerializedObject(slot);
                    if (identity.FindProperty("id").stringValue != slotToCopy) continue;
                    extra = Object.Instantiate(slot);
                    break;
                }
                Assert.That(extra, Is.Not.Null, slotToCopy);
                using var added = new SerializedObject(extra);
                edit(edited, added);
                added.ApplyModifiedPropertiesWithoutUndo();
                edited.ApplyModifiedPropertiesWithoutUndo();
                using var schema = new SerializedObject(catalog);
                var plans = schema.FindProperty("bodyPlans");
                if (additionalSpecies)
                {
                    int next = plans.arraySize++;
                    plans.GetArrayElementAtIndex(next).objectReferenceValue = plan;
                }
                else
                {
                    for (int i = 0; i < plans.arraySize; i++)
                        if (plans.GetArrayElementAtIndex(i).objectReferenceValue == original)
                            plans.GetArrayElementAtIndex(i).objectReferenceValue = plan;
                    schema.FindProperty("defaultBody").objectReferenceValue = plan;
                }
                schema.ApplyModifiedPropertiesWithoutUndo();
                return catalog.CreateWorld(37, 1, Ground);
            }
            finally
            {
                if (extra != null) Object.DestroyImmediate(extra);
                Object.DestroyImmediate(plan);
                Object.DestroyImmediate(catalog);
            }
        }

        [Test]
        public static void DormantInjurySurvivesReorderedSlotsAndSeveredBranchesStayMissing()
        {
            const string id = "retired";
            var world = World();
            Assert.That(world.Construction.Workforce.TryAdd(id, At(1), 4), Is.True);
            Assert.That(world.Bodies.TryInjure(id, "leg:left", 35), Is.True);
            Assert.That(world.Residents.TryEnroll(id), Is.True);
            Assert.That(world.Bodies.TryInjure(id, "arm:left", 1), Is.True);
            Assert.That(world.Bodies.TryReadPart(id, "hand:left", out var attached), Is.True);
            Assert.That(attached.Missing, Is.False);
            Assert.That(world.Bodies.TrySever(id, "arm:left"), Is.True);
            Assert.That(world.Bodies.TryTreat(id, "hand:left", 1), Is.False);
            Assert.That(world.Residents.TryUnenroll(id), Is.True);
            Part(world, id, "leg:left", 65);
            var saved = Save(world);
            var body = saved.construction.workers.Single().body;
            Assert.That(body.planId, Is.EqualTo("body:human"));
            Assert.That(body.parts.Select(row => row.slot), Is.EquivalentTo(new[] { "arm:left", "hand:left", "leg:left" }));

            var reordered = EditedHumanPlan("hand:left", (plan, added) =>
            {
                added.FindProperty("id").stringValue = "palm:new";
                var slots = plan.FindProperty("slots");
                int count = slots.arraySize;
                for (int i = 1; i < count; i++) slots.MoveArrayElement(i, 0);
                slots.arraySize++;
                slots.GetArrayElementAtIndex(count).objectReferenceValue = added.targetObject;
            });
            var restored = Restore(saved, reordered);
            Assert.That(restored.Residents.TryRead(id, out _), Is.False);
            Part(restored, id, "leg:left", 65);
            Part(restored, id, "leg:right", 100);
            Part(restored, id, "hand:left", 0, true);
            Part(restored, id, "palm:new", 0, true);
            Assert.That(restored.Bodies.TryTreat(id, "palm:new", 1), Is.False);
            Assert.That(restored.Residents.TryEnroll(id), Is.True);
            Assert.That(Walk(restored, id), Is.EqualTo(.825).Within(1e-8));
        }

        [Test]
        public static void SingleUnpairedPartCanSupplyWalking()
        {
            var world = EditedHumanPlan("leg:left", (plan, sole) =>
            {
                plan.FindProperty("id").stringValue = "body:test-single";
                plan.FindProperty("implants").arraySize = 0;
                plan.FindProperty("burdens").arraySize = 0;
                plan.FindProperty("physiology").objectReferenceValue = null;
                var slots = plan.FindProperty("slots");
                slots.arraySize = 1;
                slots.GetArrayElementAtIndex(0).objectReferenceValue = sole.targetObject;
                sole.FindProperty("id").stringValue = "foot";
                sole.FindProperty("parent").objectReferenceValue = null;
                var capacities = plan.FindProperty("capacities");
                for (int i = 0; i < capacities.arraySize; i++)
                {
                    var entry = capacities.GetArrayElementAtIndex(i);
                    using var identity = new SerializedObject(entry.FindPropertyRelative("capacity").objectReferenceValue);
                    if (identity.FindProperty("id").stringValue == Walking)
                        entry.FindPropertyRelative("baseline").doubleValue = 1;
                }
            }, additionalSpecies: true);
            Assert.That(world.Construction.Workforce.TryAdd("one", At(0), 4, bodyPlanId: "body:test-single"), Is.True);
            Assert.That(Walk(world, "one"), Is.EqualTo(1));
            Assert.That(world.Bodies.TryInjure("one", "foot", 25), Is.True);
            Assert.That(Walk(world, "one"), Is.EqualTo(.75));
        }

        [Test]
        public static void InvalidRecordsPreserveTheWorldAndVersionTenStartsHealthy()
        {
            const string id = "worker";
            var world = World();
            Assert.That(world.Construction.Workforce.TryAdd(id, At(0), 4), Is.True);
            Assert.That(world.Bodies.TryInjure(id, "leg:right", 20), Is.True);
            var saved = Save(world);
            var body = saved.construction.workers.Single().body;
            body.parts.Single().slot = "removed-slot";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var rejected, out var reason), Is.False);
            Assert.That(reason, Is.Not.Null.And.Not.Empty);
            Assert.That(rejected, Is.Null);
            Part(world, id, "leg:right", 80);

            saved.version = 10;
            saved.construction.workers.Single().body = null;
            var migrated = Restore(saved, world);
            Part(migrated, id, "leg:right", 100);
            Assert.That(Walk(migrated, id), Is.EqualTo(1));
        }
    }
}
