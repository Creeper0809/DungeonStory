using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.Tests.WorldContracts
{
    public static class ResidentRumorTests
    {
        private const string A = "eyewitness", B = "neighbour", C = ResidentNeedTests.Person;
        private const string Plunder = "rumor:store-plunder";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        public static void Verify()
        {
            OnlyWitnessesKnowUntilAConversationFinishes();
            RoutineMealsRollOverWhileTheWitnessRemembersTwoDistinctRaids();
            TheResidentExperiencingDistressKnowsBeforeTheNeighbour();
            AReclassifiedConsumptionEventKeepsEarlierOccurrences();
        }

        public static GridWorld CreateWitnessScene(bool openPassage)
        {
            var world = ResidentNeedTests.World(settings =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(settings);
                ResidentNeedTests.ConfigureNeed(settings, "need:fun", .55f, .012f);
                settings.FindProperty("freeSeconds").floatValue = 180;
            });
            // C starts at x=1. The two walls separate C, B, and the raider's work face at x=7.
            Edge(world, 2, BoundaryKind.Wall);
            Edge(world, 5, BoundaryKind.Wall);
            Enroll(world, A, 6);
            Enroll(world, B, 4);
            Place(world, "store", "warehouse", 8);
            PlunderWood(world, 7);
            if (openPassage) Edge(world, 5, BoundaryKind.Open);
            return world;
        }

        [Test]
        public static void OnlyWitnessesKnowUntilAConversationFinishes()
        {
            var world = CreateWitnessScene(false);
            var seen = world.Residents.GetRumors(A).Single();
            Assert.That(seen.TopicId, Is.EqualTo(Plunder));
            Assert.That(seen.IsDirect, Is.True);
            Assert.That(seen.OriginResidentId, Is.EqualTo(A));
            Assert.That(seen.Description, Does.Contain("store"));
            Assert.That(seen.Description, Does.Not.Contain("wood"));
            Assert.That(world.Residents.JournalMetrics.WitnessCandidates, Is.GreaterThan(0));
            Assert.That(world.Residents.JournalMetrics.PlunderWitnesses, Is.EqualTo(1));
            Assert.That(world.Residents.GetRumors(B), Is.Empty, "B was within range, behind a wall.");
            Assert.That(world.Residents.GetRumors(C), Is.Empty);

            Edge(world, 5, BoundaryKind.Open);
            Until(world, () => world.Residents.TryRead(A, out var resident) && resident.PartnerId == B, "A and B meet");
            Pause(world, B, true);
            world.Tick(.2, Air);
            Assert.That(world.Residents.AffinityBetween(A, B), Is.Zero);
            Assert.That(world.Residents.GetRumors(B), Is.Empty);
            Pause(world, B, false);
            Until(world, () => world.Residents.TryGetConversation(A, out _, out _), "conversation after paired play");
            Assert.That(world.Residents.TryGetConversation(A, out var partner, out var topic), Is.True);
            Assert.That(partner, Is.EqualTo(B));
            Assert.That(topic, Is.EqualTo(seen.Description));
            Assert.That(world.Residents.TryGetConversation(C, out _, out _), Is.False);
            Assert.That(world.Residents.GetRumors(B), Is.Empty);
            Pause(world, B, true);
            world.Tick(1.2, Air);
            Assert.That(world.Residents.TryGetConversation(A, out _, out _), Is.False);
            Assert.That(world.Residents.GetRumors(B), Is.Empty);
            Pause(world, B, false);
            Until(world, () => world.Residents.TryGetConversation(B, out _, out _), "second conversation starts");
            int earned = world.Residents.AffinityBetween(A, B);
            Assert.That(earned, Is.GreaterThan(0));
            world = Reload(world);
            Assert.That(world.Residents.AffinityBetween(A, B), Is.EqualTo(earned));
            Assert.That(world.Residents.GetRumors(B), Is.Empty);
            Assert.That(world.Residents.TryGetConversation(A, out _, out _), Is.False);

            Until(world, () => world.Residents.GetRumors(B).Count > 0, "A tells B after meeting again");
            var heard = world.Residents.GetRumors(B).Single();
            Assert.That(heard.EventId, Is.EqualTo(seen.EventId));
            Assert.That(heard.TopicId, Is.EqualTo(seen.TopicId));
            Assert.That(heard.Description, Is.EqualTo(seen.Description));
            Assert.That(heard.IsDirect, Is.False);
            Assert.That(heard.OriginResidentId, Is.EqualTo(A));
            Assert.That(heard.LastSpeakerId, Is.EqualTo(A));
            Assert.That(world.Residents.GetRumors(C), Is.Empty);
            Assert.That(world.Residents.JournalMetrics.Transfers, Is.EqualTo(1));
            Assert.That(world.Residents.JournalMetrics.CompletedConversations, Is.EqualTo(1));

            int afterTalk = world.Residents.AffinityBetween(A, B);
            world = Reload(world);
            world.Tick(.1, Air);
            Assert.That(world.Residents.AffinityBetween(A, B), Is.EqualTo(afterTalk));
            Assert.That(world.Residents.GetRumors(B).Single().EventId, Is.EqualTo(seen.EventId));
            Pause(world, A, true);
            Edge(world, 2, BoundaryKind.Open);
            Until(world, () => world.Residents.GetRumors(C).Count > 0, "B tells C");
            var relayed = world.Residents.GetRumors(C).Single();
            Assert.That(relayed.EventId, Is.EqualTo(seen.EventId));
            Assert.That(relayed.IsDirect, Is.False);
            Assert.That(relayed.Description, Is.EqualTo(seen.Description));
            Assert.That(relayed.OriginResidentId, Is.EqualTo(A));
            Assert.That(relayed.LastSpeakerId, Is.EqualTo(B));

            Pause(world, B, true);
            Pause(world, A, false);
            var duplicateSkips = world.Residents.JournalMetrics.DuplicateSkips;
            Until(world, () => world.Residents.AffinityBetween(A, C) > 0 &&
                world.Residents.JournalMetrics.DuplicateSkips > duplicateSkips, "C meets the original witness");
            var direct = world.Residents.GetRumors(A).Single();
            Assert.That(direct.EventId, Is.EqualTo(seen.EventId));
            Assert.That(direct.IsDirect, Is.True);
            Assert.That(direct.OriginResidentId, Is.EqualTo(A));
            Assert.That(direct.LastSpeakerId, Is.EqualTo(seen.LastSpeakerId));
            Assert.That(world.Defense.LootTaken, Is.EqualTo(2));
            Assert.That(world.Facilities.TryGetSnapshot("store", out var store), Is.True);
            Assert.That(store.Inventory.Count("wood"), Is.Zero);
        }

        [Test]
        public static void RoutineMealsRollOverWhileTheWitnessRemembersTwoDistinctRaids()
        {
            var world = ResidentNeedTests.World(settings =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(settings);
                ResidentNeedTests.ConfigureNeed(settings, ResidentNeedTests.Hunger, 0, .65f);
            });
            Place(world, "store", "warehouse", 3);
            PlunderWood(world, 2);
            var first = world.Residents.GetRumors(C).Single();
            Place(world, "dining", "table", 0);
            long firstMealId = 0;
            for (int meal = 1; meal <= 21; meal++)
            {
                Assert.That(world.Facilities.TryDepositItem("dining", "meal", 1), Is.True);
                Until(world, () => world.Residents.TryRead(C, out var resident) && resident.Meals == meal, "meal " + meal);
                if (meal == 1) firstMealId = world.Residents.GetRecentActivity(C).Single(row => row.KindId == "journal:meal").EventId;
            }
            world = Reload(world);
            var meals = world.Residents.GetRecentActivity(C).Where(row => row.KindId == "journal:meal").ToArray();
            Assert.That(meals.Length, Is.EqualTo(20));
            Assert.That(meals.Select(row => row.EventId), Is.Unique);
            Assert.That(meals.Select(row => row.EventId), Is.Ordered.Descending);
            Assert.That(meals.All(row => row.EventId > firstMealId && !string.IsNullOrWhiteSpace(row.Description)), Is.True);
            Assert.That(world.Residents.GetRumors(C).Single().Description, Is.EqualTo(first.Description));
            PlunderWood(world, 2);
            var rumors = world.Residents.GetRumors(C);
            Assert.That(rumors.Count, Is.EqualTo(2));
            Assert.That(rumors.All(row => row.IsDirect && row.TopicId == Plunder), Is.True);
            Assert.That(rumors.Max(row => row.EventId), Is.GreaterThan(meals[0].EventId));
            Assert.That(rumors.Any(row => row.EventId == first.EventId), Is.True);

            var save = ResidentNeedTests.Save(world);
            var owner = save.residents.actors.Single(actor => actor.id == C);
            owner.memories[0].fact = save.residents.lastEventId + 1;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var rejected, out var error), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(error, Is.Not.Empty);
            Assert.That(world.Residents.GetRumors(C).Count, Is.EqualTo(2));

            ResidentNeedTests.WriteLegacySandboxNeeds(save, 16);
            save.residents.lastEventId = 0;
            save.residents.journalTime = 0;
            save.residents.facts = null;
            owner.history = null;
            owner.memories = null;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out rejected, out error), Is.False);
            Assert.That(rejected, Is.Null);
            Assert.That(error, Does.Contain("version"));

            // An empty journal in a supported save must not erase an actor's meal or raid counters.
            save = ResidentNeedTests.Save(world);
            owner = save.residents.actors.Single(actor => actor.id == C);
            owner.history = Array.Empty<SavedActivityRecord>();
            owner.memories = Array.Empty<SavedRumorMemory>();
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var resumed, out error), Is.True, error);
            Assert.That(resumed.Residents.GetRumors(C), Is.Empty);
            Assert.That(resumed.Residents.GetRecentActivity(C), Is.Empty);
            Assert.That(resumed.Residents.TryRead(C, out var diner), Is.True);
            Assert.That(diner.Meals, Is.EqualTo(21));
            Assert.That(resumed.Defense.LootTaken, Is.EqualTo(4));
        }

        [Test]
        public static void TheResidentExperiencingDistressKnowsBeforeTheNeighbour()
        {
            var world = ResidentNeedTests.World(settings =>
            {
                ResidentNeedTests.HoldNeedsAtFraction(settings);
                ResidentNeedTests.ConfigureNeed(settings, ResidentNeedTests.Hunger, 0, 0);
                settings.FindProperty("baseMood").floatValue = 0;
                settings.FindProperty("maxBreakdownChance").floatValue = 1;
            });
            world.Tick(29, Air);
            Enroll(world, B, 1);
            Until(world, () => world.Residents.TryRead(C, out var resident) && resident.FixationCause != null,
                "sustained hunger causes loss of control");
            var distress = world.Residents.GetRumors(C).Single();
            Assert.That(distress.TopicId, Is.EqualTo("rumor:distress"));
            Assert.That(distress.IsDirect, Is.True);
            Assert.That(distress.OriginResidentId, Is.EqualTo(C));
            Assert.That(world.Residents.GetRumors(B), Is.Empty, "Sharing the cell does not make a neighbour a participant.");
            Assert.That(world.Residents.GetRecentActivity(C).Any(row => row.EventId == distress.EventId &&
                row.KindId == "journal:distress-started"), Is.True);
        }

        [Test]
        public static void AReclassifiedConsumptionEventKeepsEarlierOccurrences()
        {
            const string customEvent = "journal:communal-meal";
            var world = DiningWorld(true);
            Place(world, "dining", "table", 0);
            Assert.That(world.Facilities.TryDepositItem("dining", "meal", 2), Is.True);
            Until(world, () => world.Residents.TryRead(C, out var resident) && resident.Meals == 2, "two communal meals");
            var summary = world.Residents.GetRecentActivity(C).Single();
            Assert.That(summary.KindId, Is.EqualTo(customEvent));
            Assert.That(summary.Count, Is.EqualTo(2));

            var saved = ResidentNeedTests.Save(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, DiningWorld(false), out var restored,
                out var reason), Is.True, reason);
            var previous = restored.Residents.GetRecentActivity(C).Single();
            Assert.That(previous.EventId, Is.EqualTo(summary.EventId));
            Assert.That(previous.Count, Is.EqualTo(2));
            Assert.That(restored.Facilities.TryDepositItem("dining", "meal", 1), Is.True);
            Until(restored, () => restored.Residents.TryRead(C, out var resident) && resident.Meals == 3, "third communal meal");
            var records = Reload(restored).Residents.GetRecentActivity(C);
            Assert.That(records.Select(row => row.Count), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(records.All(row => row.KindId == customEvent), Is.True);
            Assert.That(records[0].EventId, Is.GreaterThan(records[1].EventId));

            GridWorld DiningWorld(bool important)
            {
                var copies = new List<ScriptableObject>();
                try
                {
                    return ResidentNeedTests.World(settings =>
                    {
                        ResidentNeedTests.HoldNeedsAtFraction(settings);
                        ResidentNeedTests.ConfigureNeed(settings, ResidentNeedTests.Hunger, 0, .65f);
                        var journal = Copy<ResidentJournalCatalogSO>("Resident journal");
                        using var journalData = new SerializedObject(journal);
                        journalData.FindProperty("importantLimit").intValue = 1;
                        journalData.ApplyModifiedPropertiesWithoutUndo();
                        settings.FindProperty("journal").objectReferenceValue = journal;

                        var kind = Copy<ResidentJournalEventSO>("Meal completed");
                        using var eventData = new SerializedObject(kind);
                        eventData.FindProperty("id").stringValue = customEvent;
                        eventData.FindProperty("important").boolValue = important;
                        eventData.ApplyModifiedPropertiesWithoutUndo();
                        var action = Copy<ResidentMealSO>("Eat stocked food");
                        using var actionData = new SerializedObject(action);
                        actionData.FindProperty("completedEvent").objectReferenceValue = kind;
                        actionData.ApplyModifiedPropertiesWithoutUndo();
                        var activity = Copy<ResidentActivitySO>("Eat a meal");
                        using var activityData = new SerializedObject(activity);
                        activityData.FindProperty("action").objectReferenceValue = action;
                        activityData.ApplyModifiedPropertiesWithoutUndo();
                        var activities = settings.FindProperty("activities");
                        // Only replace the meal. Other intake actions are required by journey supplies.
                        var original = AssetDatabase.LoadAssetAtPath<ResidentActivitySO>("Assets/Settings/World/SandboxContent/Eat a meal.asset");
                        int meal = Enumerable.Range(0, activities.arraySize)
                            .Single(i => activities.GetArrayElementAtIndex(i).objectReferenceValue == original);
                        activities.GetArrayElementAtIndex(meal).objectReferenceValue = activity;
                        settings.FindProperty("sustainedNeeds").arraySize = 0;
                    }, catalog =>
                    {
                        // The sandbox dining custom requires the original meal object, which this fixture replaces.
                        catalog.FindProperty("diningCulture").objectReferenceValue = null;
                    });
                }
                finally { foreach (var copy in copies) UnityEngine.Object.DestroyImmediate(copy); }

                T Copy<T>(string name) where T : ScriptableObject
                {
                    var asset = AssetDatabase.LoadAssetAtPath<T>("Assets/Settings/World/SandboxContent/" + name + ".asset");
                    Assert.That(asset, Is.Not.Null, name);
                    var copy = UnityEngine.Object.Instantiate(asset);
                    copies.Add(copy);
                    return copy;
                }
            }
        }

        private static void PlunderWood(GridWorld world, int entry)
        {
            int taken = world.Defense.LootTaken;
            Assert.That(world.Facilities.TryDepositItem("store", "wood", 2), Is.True);
            Assert.That(world.Defense.TryAnnounceRaid("warehouse-raid", "store", out var notice), Is.True);
            Assert.That(world.Defense.TrySendRaider(notice, "invader:scout", new CellCoord(entry, 0)), Is.True);
            Until(world, () => world.Defense.LootTaken == taken + 2, "raider takes two wood");
        }

        private static void Enroll(GridWorld world, string id, int x)
        {
            Assert.That(world.Construction.Workforce.TryAdd(id, new CellCoord(x, 0), 4), Is.True);
            Assert.That(world.Residents.TryEnroll(id), Is.True);
        }

        private static void Place(GridWorld world, string id, string kind, int x) =>
            Assert.That(world.Facilities.TryPlaceForSetup(id, kind, new CellCoord(x, 0), 0, out var reason), Is.True, reason);

        private static void Edge(GridWorld world, int x, BoundaryKind kind) =>
            Assert.That(world.TryChangeBoundary(new BoundaryCoord(x, 0, BoundaryAxis.Vertical), new CellBoundary(kind),
                out _, out var reason), Is.True, reason.ToString());

        private static void Pause(GridWorld world, string id, bool value) =>
            Assert.That(world.Construction.Workforce.SetPaused(id, value), Is.True);

        private static GridWorld Reload(GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(ResidentNeedTests.Save(world), world,
                out var restored, out var error), Is.True, error);
            return restored;
        }

        private static void Until(GridWorld world, Func<bool> condition, string expected)
        {
            for (int i = 0; i < 1200 && !condition(); i++) world.Tick(.1, Air);
            Assert.That(condition(), Is.True, expected);
        }
    }
}
