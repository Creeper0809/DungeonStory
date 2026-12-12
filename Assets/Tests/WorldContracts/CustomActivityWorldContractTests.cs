using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Customs;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Quests;
using DungeonStory.World.Quests.Integration;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public sealed class CustomActivityWorldContractTests
    {
        private const string Person = ResidentNeedTests.Person, Facility = "custom-bed", Practice = "custom:rest-practice";
        private const string Observation = "observation:rest", Knowledge = "knowledge:picture-book-dining";
        private const string Quest = "quest:rest-observation", ObserveAction = "observe-rest";
        private const string ObserverRecord = "Watched an actual resident resting", SubjectRecord = "A visitor observed the completed rest";
        private static readonly EnvironmentStepInputs Air = new(20, 70);
        private static readonly RoomArrangementRequirements Room = new(new[] { new RoomArrangementRequirement("bed", 1, definitionId: "bed") });
        private static GridWorld Create(bool foreignActivity = false, bool mismatchedKind = false, bool actualCustomerObservation = false, List<Object> lifetime = null)
        {
            var temporary = new List<Object>();
            T Make<T>() where T : ScriptableObject { var item = ScriptableObject.CreateInstance<T>(); temporary.Add(item); return item; }
            var condition = Make<CustomActivityConditionSO>();
            var custom = Make<DiningCustomSO>();
            var culture = Make<DiningCultureCatalogSO>();
            var room = Make<RoomArrangementSO>();
            try
            {
                var bed = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>("Assets/Settings/World/SandboxContent/Bed.asset");
                Edit(room, s =>
                {
                    var rows = s.FindProperty("requirements"); rows.arraySize = 1;
                    var row = rows.GetArrayElementAtIndex(0); row.FindPropertyRelative("key").stringValue = "bed";
                    row.FindPropertyRelative("facility").objectReferenceValue = bed; row.FindPropertyRelative("count").intValue = 1;
                });
                Edit(condition, s =>
                {
                    s.FindProperty("kind").enumValueIndex = (int)(mismatchedKind ? ResidentActivityKind.Consumption : ResidentActivityKind.FacilityUse);
                    var activity = AssetDatabase.LoadAssetAtPath<ResidentActivitySO>("Assets/Settings/World/SandboxContent/Sleep in a bed.asset");
                    if (foreignActivity) { activity = Object.Instantiate(activity); temporary.Add(activity); }
                    s.FindProperty("activity").objectReferenceValue = activity;
                });
                Edit(custom, s =>
                {
                    s.FindProperty("id").stringValue = Practice; s.FindProperty("label").stringValue = "Rest ritual";
                    s.FindProperty("narration").stringValue = "Completed rest ritual"; s.FindProperty("condition").objectReferenceValue = condition;
                    s.FindProperty("room").objectReferenceValue = room; s.FindProperty("seconds").doubleValue = 2;
                    s.FindProperty("knowledge").objectReferenceValue = AssetDatabase.LoadAssetAtPath<ResearchProjectSO>("Assets/Settings/World/SandboxContent/DiningCulture/Picture book dining knowledge.asset");
                    s.FindProperty("mood").objectReferenceValue = AssetDatabase.LoadAssetAtPath<ResidentMoodEffectSO>("Assets/Settings/World/SandboxContent/DiningCulture/Happy with picture book dining.asset");
                });
                Edit(culture, s => { var rows = s.FindProperty("customs"); rows.arraySize = 1; rows.GetArrayElementAtIndex(0).objectReferenceValue = custom; });
                HumanObservationSO observation = null;
                QuestDefinitionSO quest = null;
                if (actualCustomerObservation)
                {
                    observation = Make<HumanObservationSO>();
                    Edit(observation, o =>
                    {
                        o.FindProperty("id").stringValue = Observation; o.FindProperty("label").stringValue = "Watch actual rest";
                        o.FindProperty("knowledge").objectReferenceValue = AssetDatabase.LoadAssetAtPath<ResearchProjectSO>("Assets/Settings/World/SandboxContent/DiningCulture/Picture book dining knowledge.asset");
                        o.FindProperty("bodyPlan").objectReferenceValue = AssetDatabase.LoadAssetAtPath<BodyPlanSO>("Assets/Settings/World/SandboxContent/Human body.asset");
                        o.FindProperty("condition").objectReferenceValue = condition; o.FindProperty("room").objectReferenceValue = room;
                        o.FindProperty("actionKey").stringValue = ObserveAction; o.FindProperty("seconds").doubleValue = .5;
                        o.FindProperty("capacity").intValue = 1; o.FindProperty("favor").doubleValue = 1;
                        o.FindProperty("observerMood").objectReferenceValue = AssetDatabase.LoadAssetAtPath<ResidentMoodEffectSO>("Assets/Settings/World/SandboxContent/DiningCulture/Curious about human meals.asset");
                        o.FindProperty("captiveMood").objectReferenceValue = AssetDatabase.LoadAssetAtPath<ResidentMoodEffectSO>("Assets/Settings/World/SandboxContent/DiningCulture/Uneasy under watching eyes.asset");
                        o.FindProperty("observerNarration").stringValue = ObserverRecord; o.FindProperty("captiveNarration").stringValue = SubjectRecord;
                    });
                    Edit(culture, c => { var rows = c.FindProperty("observations"); rows.arraySize = 1; rows.GetArrayElementAtIndex(0).objectReferenceValue = observation; });
                    var slot = AssetDatabase.LoadAssetAtPath<QuestTargetSlotSO>("Assets/Settings/World/SandboxContent/Quests/Quest work or dining facility slot.asset");
                    var objective = Make<MealObservationObjectiveSO>();
                    Edit(objective, o =>
                    {
                        o.FindProperty("key").stringValue = "observe-rest"; o.FindProperty("label").stringValue = "Observe the completed rest";
                        o.FindProperty("required").doubleValue = 1; o.FindProperty("observation").objectReferenceValue = observation;
                        o.FindProperty("targetSlot").objectReferenceValue = slot; o.FindProperty("targetOnly").boolValue = true;
                    });
                    quest = Make<QuestDefinitionSO>();
                    Edit(quest, q =>
                    {
                        q.FindProperty("id").stringValue = Quest; q.FindProperty("title").stringValue = "See the rest custom";
                        var slots = q.FindProperty("targetSlots"); slots.arraySize = 1; slots.GetArrayElementAtIndex(0).objectReferenceValue = slot;
                        var stages = q.FindProperty("stages"); stages.arraySize = 1;
                        var stage = stages.GetArrayElementAtIndex(0); stage.FindPropertyRelative("key").stringValue = "watch";
                        stage.FindPropertyRelative("policy").enumValueIndex = (int)QuestStagePolicy.All;
                        var objectives = stage.FindPropertyRelative("objectives"); objectives.arraySize = 1;
                        objectives.GetArrayElementAtIndex(0).objectReferenceValue = objective;
                    });
                }
                var world = ResidentNeedTests.World(s =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(s, .8f); ResidentNeedTests.ConfigureNeed(s, "need:sleep", .1f, 0);
                    s.FindProperty("maxBreakdownChance").floatValue = 0; s.FindProperty("sustainedNeeds").arraySize = 0;
                    if (!actualCustomerObservation) return;
                    var tree = Object.Instantiate((CharacterRoleTreeSO)s.FindProperty("customerTree").objectReferenceValue); temporary.Add(tree);
                    var action = Make<CharacterRoleActionSO>(); Edit(action, a => a.FindProperty("actionKey").stringValue = ObserveAction);
                    Edit(tree, t =>
                    {
                        var behaviors = t.FindProperty("behaviors");
                        Assert.That(behaviors.arraySize, Is.GreaterThan(0), "The actual customer role tree must have authored behaviors.");
                        behaviors.InsertArrayElementAtIndex(0); behaviors.GetArrayElementAtIndex(0).objectReferenceValue = action;
                    });
                    s.FindProperty("customerTree").objectReferenceValue = tree;
                }, s =>
                {
                    s.FindProperty("diningCulture").objectReferenceValue = culture;
                    if (!actualCustomerObservation) return;
                    var catalog = Object.Instantiate((QuestCatalogSO)s.FindProperty("quests").objectReferenceValue); temporary.Add(catalog);
                    Edit(catalog, q => { var rows = q.FindProperty("quests"); rows.GetArrayElementAtIndex(rows.arraySize++).objectReferenceValue = quest; });
                    s.FindProperty("quests").objectReferenceValue = catalog;
                }, height: 3);
                var shell = new List<BoundaryEdit>();
                for (int x = 0; x < world.Grid.Width; x++)
                {
                    shell.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                    shell.Add(new BoundaryEdit(new BoundaryCoord(x, world.Grid.Height, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
                }
                for (int y = 0; y < world.Grid.Height; y++)
                {
                    shell.Add(new BoundaryEdit(new BoundaryCoord(0, y, BoundaryAxis.Vertical), new CellBoundary(actualCustomerObservation && y == 0 ? BoundaryKind.OpenDoor : BoundaryKind.Wall)));
                    shell.Add(new BoundaryEdit(new BoundaryCoord(world.Grid.Width, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
                }
                Assert.That(world.TryChangeBoundaries(shell, out _, out var failure), Is.True, failure.ToString());
                Assert.That(world.Rooms.IsExterior(new CellCoord(4, 0)), Is.False, "The activity custom requires a real enclosed bedroom.");
                Assert.That(world.Research.TryGrantUnlock("contract:rest-learning", Knowledge, out var reason), Is.True, reason);
                Assert.That(world.Facilities.TryPlaceForSetup(Facility, "bed", new CellCoord(4, 0), 0, out reason), Is.True, reason);
                Assert.That(world.Residents.TryAssignSleepingPlace(Person, Facility, out reason), Is.True, reason);
                Assert.That(world.RoomArrangements.Evaluate(Facility, Room).Satisfied, Is.True);
                return world;
            }
            finally
            {
                // QuestCampaign retains authored definitions for scene-reload compilation.
                if (actualCustomerObservation && lifetime != null) lifetime.AddRange(temporary);
                else foreach (var item in temporary) Object.DestroyImmediate(item);
            }
        }
        private static void Edit(Object item, Action<SerializedObject> write)
        { using var data = new SerializedObject(item); write(data); data.ApplyModifiedPropertiesWithoutUndo(); }
        private static void Until(GridWorld world, Func<bool> reached)
        {
            for (int i = 0; i < 600 && !reached(); i++) world.Tick(.1, Air);
            if (reached()) return;
            world.Residents.TryRead(Person, out var resident);
            world.Construction.Workforce.TryReadWorker(Person, out var worker);
            world.Facilities.TryGetSnapshot(Facility, out var bed);
            world.Residents.TryReadSatisfaction(Person, "need:sleep", out var sleep);
            Assert.Fail("activity=" + resident.ActivityId + " action=" + resident.Action + " target=" + resident.TargetId +
                " using=" + resident.UsingFacility + " primitive=" + resident.GroundRest + " status=" + resident.SelfCareStatus +
                " serial=" + resident.ActivitySerial + " elapsed=" + resident.FacilityUseSeconds + " cell=" + worker.Cell +
                " next=" + worker.NextCell + " speed=" + worker.WalkingCellsPerSecond + " sleep=" + sleep +
                " assigned=" + world.Residents.ReadAssignedSleepingPlace(Person) + " seats=" + bed.OccupiedSeats +
                " holder=" + bed.SeatHolder(0) + " room=" + world.RoomArrangements.Evaluate(Facility, Room).Satisfied +
                " knowledge=" + world.Research.HasKnowledge(Knowledge));
        }
        private static GridWorld Reload(GridWorld world)
        { Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world, out var loaded, out var reason), Is.True, reason); return loaded; }
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void AuthoringRejectsForeignActivityIdentityAndMismatchedExecutionKind(bool foreign, bool mismatch)
        { Assert.Throws<ArgumentException>(() => Create(foreign, mismatch)); }

        [Test]
        public void FacilityPracticeAndObservationUseRealCompletionAcrossJsonWithoutDuplicatingEffects()
        {
            var world = Create();
            Until(world, () => world.Customs.TryReadPractice(Person, out var progress) && progress.Elapsed > 0);
            Assert.That(world.Residents.TryRead(Person, out var started), Is.True);
            Assert.That(started.ActivitySerial, Is.GreaterThan(0));
            var source = new Source(world);
            var simulation = new CustomsSimulation(source);
            var observation = new ObservationDefinition(Observation, "Watch rest", Knowledge, "body:human", Room, "watch-rest", .5, 1, 1,
                new MoodEffectDefinition("mood:rest-watched", .1, 30), new MoodEffectDefinition("mood:rest-observed", .1, 30),
                "Watched rest", "Rest was observed", activityId: started.ActivityId, kind: ResidentActivityKind.FacilityUse);
            simulation.Configure(Array.Empty<DiningCustomDefinition>(), new[] { observation });
            void Hook(GridWorld owner) => owner.Residents.ActivityCompleted += (kind, actor, activity, facility, serial, cell) =>
                simulation.CompleteActivity(kind, activity, actor, facility, serial, cell);
            Hook(world);
            Assert.That(simulation.TryOfferObservation("observer", default, _ => 1, out var offer), Is.True);
            Assert.That(simulation.TryStartObservation("observer", offer.Id), Is.True);
            simulation.AdvanceObservation("observer", offer.Cell, true, .25);
            var saved = JsonUtility.FromJson<CustomsCheckpoint>(JsonUtility.ToJson(simulation.Capture()));
            world = Reload(world); source.World = world;
            Assert.That(world.Residents.TryRead(Person, out var resumed), Is.True);
            Assert.That(resumed.ActivitySerial, Is.EqualTo(started.ActivitySerial));
            var next = new CustomsSimulation(source); simulation.CopyDefinitionsTo(next); next.Restore(saved); simulation = next; Hook(world);
            simulation.AdvanceObservation("observer", offer.Cell, true, .25);
            Assert.That(source.Rewards, Is.Zero);
            Until(world, () => source.Rewards == 1);
            Assert.That(world.Customs.TryReadPractice(Person, out _), Is.False);
            Assert.That(source.Moods, Is.EqualTo(2));
            world = Reload(world); source.World = world;
            simulation.CompleteActivity(ResidentActivityKind.FacilityUse, started.ActivityId, Person, Facility, started.ActivitySerial, default);
            Assert.That(source.Rewards, Is.EqualTo(1)); Assert.That(source.Moods, Is.EqualTo(2));
        }
        [Test]
        public void ActualCustomerObservesFacilityUseAndCompletesQuestAcrossJsonExactlyOnce()
        {
            var lifetime = new List<Object>();
            try
            {
                var world = Create(actualCustomerObservation: true, lifetime: lifetime);
                int remainingTicks = 600;
                void Wait(Func<bool> reached)
                {
                    while (remainingTicks > 0 && !reached()) { world.Tick(.1, Air); remainingTicks--; }
                    Assert.That(reached(), Is.True, "The complete customer/quest scenario has a 60-second game-time budget. Customers: " +
                        string.Join(";", world.Shops.Customers.Select(c => c.CharacterId + ":" + c.Phase + ":" + c.Cell + ":" + c.ExperienceId)));
                }
                Assert.That(world.Facilities.TryPlaceForSetup("observation-shelf", "shop-shelf", new CellCoord(12, 0), 0, out var reason), Is.True, reason);
                Assert.That(world.Facilities.TryPlaceForSetup("observation-checkout", "shop-checkout", new CellCoord(17, 0), 0, out reason), Is.True, reason);
                Assert.That(world.Facilities.TryDepositItem("observation-shelf", "drinking-water", 1), Is.True);
                Assert.That(world.TryOfferQuest(Quest, Person, Facility, out reason), Is.True, reason);
                var questId = world.Quests.ReadAll().Single(q => q.DefinitionKey == Quest).InstanceKey;
                Assert.That(world.QuestCommands.TryAccept(questId, out reason), Is.True, reason);
                Wait(() => world.Customs.TryReadPractice(Person, out var practice) && practice.Elapsed > 0);
                Assert.That(world.Residents.TryRead(Person, out var resident), Is.True); long serial = resident.ActivitySerial;
                // DoorPassages closes an unused opening while the resident starts resting.
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(0, 0, BoundaryAxis.Vertical),
                    new CellBoundary(BoundaryKind.OpenDoor), out _, out var entranceFailure), Is.True, entranceFailure.ToString());
                Assert.That(world.Shops.TryResolveEntrance(new CellCoord(0, 0), out _), Is.True);
                Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10, 1), Is.True);
                string guest = world.Shops.Customers.Single().CharacterId;
                Assert.That(world.Patrons.TryRead(guest, out var patron), Is.True); double favor = patron.Favor;
                Wait(() => world.Customs.TryReadObservation(guest, out var progress) && progress.Elapsed >= .1);
                var customer = world.Shops.Customers.Single(c => c.CharacterId == guest);
                Assert.That(customer.ExperienceId, Is.Not.Null.And.Not.Empty);
                Assert.That(customer.Cell, Is.Not.EqualTo(new CellCoord(0, 0)), "The actual customer walks from the entrance to an observation cell.");
                Assert.That(world.Quests.TryRead(questId, out var beforeQuest) && beforeQuest.Status == QuestStatus.Active, Is.True);
                Assert.That(RecordCount(world, guest, ObserverRecord), Is.Zero);
                Assert.That(RecordCount(world, Person, SubjectRecord), Is.Zero);
                Assert.That(world.Patrons.TryRead(guest, out patron) && patron.Favor == favor, Is.True);
                Assert.That(world.Customs.TryReadObservation(guest, out var before), Is.True);
                world = Reload(world);
                Assert.That(world.Residents.TryRead(Person, out resident) && resident.ActivitySerial == serial, Is.True);
                Assert.That(world.Customs.TryReadObservation(guest, out var resumed), Is.True);
                Assert.That(resumed.Elapsed, Is.EqualTo(before.Elapsed).Within(1e-9));
                Assert.That(world.Quests.TryRead(questId, out var pending) && pending.Status == QuestStatus.Active, Is.True);
                Wait(() => world.Quests.TryRead(questId, out var completed) && completed.Status == QuestStatus.Claimable);
                Assert.That(world.Patrons.TryRead(guest, out patron), Is.True); Assert.That(patron.Favor, Is.EqualTo(favor + 1));
                Assert.That(RecordCount(world, guest, ObserverRecord), Is.EqualTo(1));
                Assert.That(RecordCount(world, Person, SubjectRecord), Is.EqualTo(1));
                Assert.That(world.Residents.TryReadMoodEffectContribution(guest, out var mood) && mood > 0, Is.True);
                Assert.That(world.Customs.TryReadObservation(guest, out _), Is.False);
                world = Reload(world);
                Assert.That(remainingTicks, Is.GreaterThanOrEqualTo(2)); remainingTicks -= 2; world.Tick(.2, Air);
                Assert.That(world.Quests.TryRead(questId, out var restored) && restored.Status == QuestStatus.Claimable, Is.True);
                Assert.That(world.Patrons.TryRead(guest, out patron) && patron.Favor == favor + 1, Is.True);
                Assert.That(RecordCount(world, guest, ObserverRecord), Is.EqualTo(1));
                Assert.That(RecordCount(world, Person, SubjectRecord), Is.EqualTo(1));
            }
            finally { foreach (var item in lifetime) Object.DestroyImmediate(item); }
        }
        private static int RecordCount(GridWorld world, string actor, string text) =>
            world.Residents.GetRecentActivity(actor).Where(record => record.Description.Contains(text)).Sum(record => record.Count);

        // The producer is the real resident executor. This controlled observer isolates
        // Customs progress/reward semantics from customer pathfinding and admission.
        private sealed class Source : ICustomsWorld
        {
            internal GridWorld World; internal int Rewards, Moods;
            private readonly HashSet<string> credited = new();
            internal Source(GridWorld world) { World = world; }
            public bool Knows(string id) => World.Research.HasKnowledge(id);
            public bool RoomMatches(string facility, RoomArrangementRequirements room) => World.RoomArrangements.Evaluate(facility, room).Satisfied;
            public bool UsesBody(string actor, string body) => World.Bodies.UsesBodyPlan(actor, body);
            public int ActivityCount => 1;
            public bool TryReadActivity(int index, out ObservedActivity activity) => TryReadActivity(Person, out activity);
            public bool TryReadActivity(string actor, out ObservedActivity activity)
            {
                activity = default;
                if (actor != Person || !World.Residents.TryRead(actor, out var state) || !state.UsingFacility ||
                    !World.Construction.Workforce.TryReadWorker(actor, out var worker)) return false;
                activity = new ObservedActivity(actor, state.TargetId, worker.Cell, state.ActivitySerial,
                    state.FacilityUseDuration - state.FacilityUseSeconds, state.ActivityId, ResidentActivityKind.FacilityUse); return true;
            }
            public bool TryFindWatchingPlace(string actor, CellCoord origin, in ObservedActivity activity, int distance,
                Func<CellCoord, long?> cost, Predicate<CellCoord> available, out CellCoord cell, out long route)
            { cell = new CellCoord(2, 0); route = 1; return available(cell); }
            public bool CanWatch(string actor, CellCoord cell, in ObservedActivity activity, int distance) => true;
            public bool HasExperienced(string actor, string experience) => credited.Contains(actor);
            public bool CreditExperience(string actor, string experience, double favor)
            { if (!credited.Add(actor)) return false; Rewards++; return true; }
            public bool ApplyMood(string actor, string source, MoodEffectDefinition effect) { Moods++; return true; }
            public void Record(string actor, string text, CellCoord cell) { }
        }
    }
}
