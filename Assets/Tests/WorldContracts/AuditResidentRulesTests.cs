using System;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Persistence;
using DungeonStory.World.Relationships;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class AuditResidentRulesTests
    {
        private const string Folder = "Assets/Settings/World/SandboxContent/";
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        public static void Verify()
        {
            HospitalityRetentionUsesMeetingsAndPreservesPersonalRelations(1);
            HospitalityRetentionUsesMeetingsAndPreservesPersonalRelations(2);
            foreach (var sample in new[] { (2999d, 1.2499444444444444), (3000d, 1.25), (3001d, 1.2508333333333332), (3059d, 1.2991666666666666), (3060d, 1.30) })
                FinalPracticeSegmentAndSavedCapAgree(sample.Item1, sample.Item2);
            foreach (string producer in new[] { "checkoutCompleted", "harvestCompleted", "shipmentDelivered", "healthHistory", "expedition", "admissionHistory" })
                EveryJournalProducerBindsBeforeRumorCompilation(producer);
            LowerImportantLimitUsesLiveCompactionAndKeepsStoredCounts(false, 1, 1, 1, 2);
            LowerImportantLimitUsesLiveCompactionAndKeepsStoredCounts(false, 5, 2, 7, 12);
            LowerImportantLimitUsesLiveCompactionAndKeepsStoredCounts(true, 5, 2, 7, 7);
            JournalProtectsReferencedPersonAndIgnoresMatchingFacilityDetail(false);
            JournalProtectsReferencedPersonAndIgnoresMatchingFacilityDetail(true);
            for (int phase = 0; phase < 3; phase++) CustomerRejectsHazardBeforeBookingDuringTravelAndDuringSleep(phase);
            ResidentAndCustomerUseOnlyTheRemainingSleepTime(false);
            ResidentAndCustomerUseOnlyTheRemainingSleepTime(true);
            ResidentServiceLookupSeesNewBedsAndLiveHazardsAfterReload();
            GuardMealSatisfactionUsesItsDeclaredNeedRegardlessOfMealOrder(false);
            GuardMealSatisfactionUsesItsDeclaredNeedRegardlessOfMealOrder(true);
            AssistedChildUsesOnlyRemainingSleepTimeAndCancelsAnUnsafeBed();
            GuardUsesOnlyTheRemainingSleepTime();
        }

        [TestCase(1)]
        [TestCase(2)]
        public static void HospitalityRetentionUsesMeetingsAndPreservesPersonalRelations(int reward)
        {
            var ledger = new RelationshipLedger();
            ledger.CreditHospitality("guest", "staff", reward);
            Assert.That(ledger.AffinityBetween("guest", "staff"), Is.EqualTo(reward));
            Assert.That(ledger.AffinityBetween("staff", "guest"), Is.Zero);
            Assert.That(ledger.LastChange("guest", "staff"), Is.EqualTo(AffinityCause.Hospitality));
            Assert.That(ledger.LastChange("staff", "guest"), Is.EqualTo(AffinityCause.None));
            Assert.That(ledger.HasLastingContact("guest"), Is.False);
            var contact = ledger.ReadContactHistory("guest", "staff");
            var loaded = new RelationshipLedger();
            loaded.RestoreBond("guest", "staff", reward, PartnershipStage.None, hospitalityCount: contact.HospitalityMeetings,
                personal: contact.Personal, reverseAffinity: ledger.AffinityBetween("staff", "guest"));
            Assert.That(loaded.HasLastingContact("guest"), Is.False);
            loaded.CreditHospitality("guest", "staff", reward);
            Assert.That(loaded.HasLastingContact("guest"), Is.True);
            Assert.That(loaded.AffinityBetween("guest", "staff"), Is.EqualTo(2 * reward));
            Assert.That(loaded.AffinityBetween("staff", "guest"), Is.Zero);
            Assert.Throws<InvalidOperationException>(() => loaded.ForgetCasualContact("guest"));
            ledger.ForgetCasualContact("guest");
            Assert.That(ledger.Count, Is.Zero);

            var personal = new RelationshipLedger();
            personal.CompleteSharedActivity("guest", "staff", 1, new PartnershipRules(4, 8, 12), false);
            Assert.That(personal.HasLastingContact("guest"), Is.True);
            var legacy = new RelationshipLedger();
            legacy.RestoreBond("guest", "staff", 1, PartnershipStage.None);
            Assert.That(legacy.AffinityBetween("guest", "staff"), Is.EqualTo(1));
            Assert.That(legacy.AffinityBetween("staff", "guest"), Is.EqualTo(1));
            Assert.That(legacy.HasLastingContact("guest"), Is.True, "An old save cannot identify the source of a legitimate personal bond.");
        }

        [TestCase(2999d, 1.2499444444444444)]
        [TestCase(3000d, 1.25)]
        [TestCase(3001d, 1.2508333333333332)]
        [TestCase(3059d, 1.2991666666666666)]
        [TestCase(3060d, 1.30)]
        public static void FinalPracticeSegmentAndSavedCapAgree(double xp, double speed)
        {
            var world = ResidentNeedTests.World(data => ResidentNeedTests.HoldNeedsAtFraction(data));
            var saved = ResidentNeedTests.Save(world);
            saved.actorPractice = new[] { new SavedActorPractice { actorId = ResidentNeedTests.Person,
                proficiencies = new[] {
                    new SavedWorkProficiency { id = "proficiency:construction-engineering", experience = xp },
                    new SavedWorkProficiency { id = "proficiency:fieldwork", experience = xp } } } };
            world = Reload(saved, world);
            Assert.That(world.TryReadPerformance(ResidentNeedTests.Person, "performance:work:construct:speed", out double actual), Is.True);
            Assert.That(actual, Is.EqualTo(speed / .85).Within(1e-9));
            world = Reload(ResidentNeedTests.Save(world), world);
            Assert.That(world.TryReadPerformance(ResidentNeedTests.Person, "performance:work:construct:speed", out actual), Is.True);
            Assert.That(actual, Is.EqualTo(speed / .85).Within(1e-9));
            saved.actorPractice[0].proficiencies[0].experience = 3061;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out _, out _), Is.False);
        }

        [TestCase("checkoutCompleted")]
        [TestCase("harvestCompleted")]
        [TestCase("shipmentDelivered")]
        [TestCase("healthHistory")]
        [TestCase("expedition")]
        [TestCase("admissionHistory")]
        public static void EveryJournalProducerBindsBeforeRumorCompilation(string producer)
        {
            var journal = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentJournalCatalogSO>(Folder + "Resident journal.asset"));
            ResidentJournalEventSO source = null;
            ResidentRumorTopicSO topic = null;
            try
            {
                using (var data = new SerializedObject(journal))
                {
                    source = Object.Instantiate((ResidentJournalEventSO)data.FindProperty(producer).objectReferenceValue);
                    topic = Object.Instantiate((ResidentRumorTopicSO)data.FindProperty("topics").GetArrayElementAtIndex(0).objectReferenceValue);
                    data.FindProperty(producer).objectReferenceValue = source;
                    data.FindProperty("topics").arraySize = 1;
                    data.FindProperty("topics").GetArrayElementAtIndex(0).objectReferenceValue = topic;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(source))
                {
                    data.FindProperty("id").stringValue = "journal:contract-source";
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(topic))
                {
                    data.FindProperty("source").objectReferenceValue = source;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                ResidentNeedTests.World(data => data.FindProperty("journal").objectReferenceValue = journal);
                using (var data = new SerializedObject(journal))
                using (var original = new SerializedObject(AssetDatabase.LoadAssetAtPath<ResidentJournalCatalogSO>(Folder + "Resident journal.asset")))
                {
                    data.FindProperty(producer).objectReferenceValue = original.FindProperty(producer).objectReferenceValue;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                Assert.Throws<ArgumentException>(() => ResidentNeedTests.World(data => data.FindProperty("journal").objectReferenceValue = journal));
            }
            finally { Object.DestroyImmediate(topic); Object.DestroyImmediate(source); Object.DestroyImmediate(journal); }
        }

        [TestCase(false, 1, 1, 1, 2)]
        [TestCase(false, 5, 2, 7, 12)]
        [TestCase(true, 5, 2, 7, 7)]
        public static void LowerImportantLimitUsesLiveCompactionAndKeepsStoredCounts(bool distinct, int firstCount, int secondCount, int lastCount, int expected)
        {
            var journal = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentJournalCatalogSO>(Folder + "Resident journal.asset"));
            try
            {
                using (var data = new SerializedObject(journal))
                {
                    data.FindProperty("importantLimit").intValue = 2;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = ResidentNeedTests.World(data => { ResidentNeedTests.HoldNeedsAtFraction(data); data.FindProperty("journal").objectReferenceValue = journal; });
                var saved = ResidentNeedTests.Save(world);
                saved.residents.lastEventId = 3;
                saved.residents.facts = new[] { Fact(1, "A"), Fact(2, "B"), Fact(3, distinct ? "C" : "A") };
                saved.residents.actors.Single(row => row.id == ResidentNeedTests.Person).history = new[] {
                    new SavedActivityRecord { fact = 1, count = firstCount, important = true },
                    new SavedActivityRecord { fact = 2, count = secondCount, important = true },
                    new SavedActivityRecord { fact = 3, count = lastCount, important = true } };
                world = Reload(saved, world);
                var records = world.Residents.GetRecentActivity(ResidentNeedTests.Person);
                Assert.That(records.Count, Is.EqualTo(2));
                Assert.That(records[0].EventId, Is.EqualTo(3));
                Assert.That(records[0].Count, Is.EqualTo(expected));
                Assert.That(records[1].EventId, Is.EqualTo(2));
                Assert.That(records[1].Count, Is.EqualTo(secondCount));
                world = Reload(ResidentNeedTests.Save(world), world);
                Assert.That(world.Residents.GetRecentActivity(ResidentNeedTests.Person)[0].Count, Is.EqualTo(expected));
            }
            finally { Object.DestroyImmediate(journal); }
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void JournalProtectsReferencedPersonAndIgnoresMatchingFacilityDetail(bool person)
        {
            var world = ResidentNeedTests.World(data => ResidentNeedTests.HoldNeedsAtFraction(data));
            Assert.That(world.Construction.Workforce.SetPaused(ResidentNeedTests.Person, true), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("shelf", "shop-shelf", new CellCoord(4, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem("shelf", "drinking-water", 1), Is.True);
            Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10, 1), Is.True);
            string guest = world.Shops.Customers.Single().CharacterId;
            var saved = ResidentNeedTests.Save(world);
            saved.residents.lastEventId = 1;
            var fact = Fact(1, guest);
            fact.kind = person ? "journal:checkout" : "journal:facility-use";
            fact.person = person ? guest : null;
            saved.residents.facts = new[] { fact };
            saved.residents.actors.Single(row => row.id == ResidentNeedTests.Person).history = new[] {
                new SavedActivityRecord { fact = 1, count = 1, important = true } };
            world = Reload(saved, world);
            world = Reload(ResidentNeedTests.Save(world), world);
            world.Shops.BeginEvacuation();
            Until(world, () => world.Shops.Customers.Count == 0);
            Assert.That(ResidentNeedTests.Save(world).residents.visitors.Any(row => row.id == guest), Is.EqualTo(person));
        }

        [TestCase(0)]
        [TestCase(1)]
        [TestCase(2)]
        public static void CustomerRejectsHazardBeforeBookingDuringTravelAndDuringSleep(int phase)
        {
            var world = CustomerRestContractTests.Create(suppliedBed: true);
            const string bed = "hazard-bed", water = "drinking-water";
            var cell = new CellCoord(8, 0);
            Assert.That(world.Facilities.TryPlaceForSetup(bed, "supply-bed-type", cell, 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem(bed, water, 1), Is.True);
            Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10, 1), Is.True);
            if (phase > 0) Until(world, () => world.Shops.Customers.Single().RestServiceId == bed);
            if (phase > 1) Until(world, () => world.Shops.Customers.Single().IsResting);
            var leak = new EnvironmentStepInputs(20, 70, new[] { new EnvironmentSource(cell, EnvironmentChannels.ToxicGas, 100) });
            for (int i = 0; i < 4; i++) world.Tick(.25, leak);
            Assert.That(world.Facilities.TryGetSnapshot(bed, out var service), Is.True);
            Assert.That(service.OccupiedSeats, Is.Zero);
            Assert.That(service.Inventory.Count(water), Is.EqualTo(phase == 2 ? 0 : 1));
            if (phase < 2) Assert.That(world.Facilities.TryWithdrawItem(bed, water, 1), Is.True, "Unused supply returns exactly once.");
            Assert.That(world.Facilities.TryWithdrawItem(bed, water, 1), Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void ResidentAndCustomerUseOnlyTheRemainingSleepTime(bool visitor)
        {
            var world = CustomerRestContractTests.Create();
            const string bed = "last-rest";
            Assert.That(world.Facilities.TryPlaceForSetup(bed, "bed", new CellCoord(8, 0), 0, out var reason), Is.True, reason);
            string actor = ResidentNeedTests.Person;
            if (visitor)
            {
                Assert.That(world.Shops.TryAdmit(new CellCoord(0, 0), 10, 1), Is.True);
                actor = world.Shops.Customers.Single().CharacterId;
                Until(world, () => world.Shops.Customers.Single().IsResting);
            }
            else
            {
                Assert.That(world.Construction.Workforce.SetPaused(actor, false), Is.True);
                Until(world, () => world.Residents.TryRead(actor, out var state) && state.UsingFacility);
            }
            var saved = ResidentNeedTests.Save(world);
            double duration, relief;
            using (var data = new SerializedObject(AssetDatabase.LoadAssetAtPath<ResidentFacilityUseSO>(Folder + "Bed use.asset")))
            { duration = data.FindProperty("seconds").floatValue; relief = data.FindProperty("relief").floatValue; }
            var needs = visitor ? saved.residents.visitors.Single(row => row.id == actor).needs : saved.residents.actors.Single(row => row.id == actor).needs;
            needs.Single(need => need.id == "need:sleep").value = .8;
            if (visitor) saved.shops.customers.Single().restElapsed = duration - .05;
            else saved.residents.actors.Single(row => row.id == actor).usedSeconds = duration - .05;
            world = Reload(saved, world);
            world.Tick(.1, Air);
            Assert.That(ResidentNeedTests.Read(world, actor, "need:sleep"), Is.EqualTo(.8 + relief * .05 / duration).Within(1e-6));
            Assert.That(world.Facilities.TryGetSnapshot(bed, out var service), Is.True);
            Assert.That(service.OccupiedSeats, Is.Zero);
        }

        [Test]
        public static void ResidentServiceLookupSeesNewBedsAndLiveHazardsAfterReload()
        {
            var world = CustomerRestContractTests.Create();
            string resident = ResidentNeedTests.Person;
            var nextCell = new CellCoord(4, 0);
            Assert.That(world.Construction.Workforce.SetPaused(resident, false), Is.True);
            // Attempt sleep before a bed exists, then invalidate that empty layout query.
            world.Tick(.1, Air);
            Assert.That(world.Facilities.TryPlaceForSetup("next-bed", "bed", nextCell, 0, out var reason), Is.True, reason);
            Until(world, () => world.Residents.TryRead(resident, out var actor) && actor.UsingFacility && actor.TargetId == "next-bed");
            var saved = ResidentNeedTests.Save(world);
            // The position is cached, but danger must still use the current environment.
            Assert.That(world.Environment.TryAddDebugValue(EnvironmentChannels.ToxicGas, nextCell, 75, out _, out var failure), Is.True, failure);
            world.Tick(.1, Air);
            Assert.That(world.Facilities.TryGetSnapshot("next-bed", out var next), Is.True);
            Assert.That(next.OccupiedSeats, Is.Zero);
            world = Reload(saved, world);
            world.Tick(.1, Air);
            Assert.That(world.Residents.TryRead(resident, out var restored), Is.True);
            Assert.That(restored.UsingFacility && restored.TargetId == "next-bed", Is.True);
            Assert.That(world.Environment.TryAddDebugValue(EnvironmentChannels.ToxicGas, nextCell, 75, out _, out failure), Is.True, failure);
            world.Tick(.1, Air);
            Assert.That(world.Facilities.TryGetSnapshot("next-bed", out next), Is.True);
            Assert.That(next.OccupiedSeats, Is.Zero);
        }

        [TestCase(false)]
        [TestCase(true)]
        public static void GuardMealSatisfactionUsesItsDeclaredNeedRegardlessOfMealOrder(bool reversed)
        {
            var activity = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentActivitySO>(Folder + "Drink water.asset"));
            ResidentMealSO drink = null;
            try
            {
                using (var data = new SerializedObject(activity))
                {
                    drink = Object.Instantiate((ResidentMealSO)data.FindProperty("action").objectReferenceValue);
                    data.FindProperty("id").stringValue = "activity:audit-thirst-meal";
                    data.FindProperty("action").objectReferenceValue = drink;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(drink))
                {
                    data.FindProperty("countsAsMeal").boolValue = true;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = ResidentNeedTests.World(data =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(data);
                    ResidentNeedTests.ConfigureNeed(data, "need:hunger", .1f, 0);
                    ResidentNeedTests.ConfigureNeed(data, "need:thirst", .8f, 0);
                    var needs = data.FindProperty("needs");
                    for (int i = 0; i < needs.arraySize; i++)
                    {
                        var need = needs.GetArrayElementAtIndex(i).FindPropertyRelative("definition");
                        using var identity = new SerializedObject(need.objectReferenceValue);
                        if (identity.FindProperty("id").stringValue == "need:hunger")
                            data.FindProperty("mealSatisfactionNeed").objectReferenceValue = need.objectReferenceValue;
                    }
                    // Keep the original drinking activity referenced by the sustained-thirst response.
                    // This additional meal competes with hunger relief without replacing that contract.
                    var activities = data.FindProperty("activities");
                    int added = activities.arraySize++;
                    activities.GetArrayElementAtIndex(added).objectReferenceValue = activity;
                    if (!reversed) activities.MoveArrayElement(added, 0);
                });
                Assert.That(world.Campaign.TryDepart(ExpeditionContractTests.Fort, new[] { ResidentNeedTests.Person }, ExpeditionMode.Direct, out var reason), Is.True, reason);
                Until(world, () => world.Campaign.Phase == ExpeditionPhase.Siege);
                var guard = world.Campaign.Guards.First();
                double hunger = ResidentNeedTests.Read(world, guard.Id, "need:hunger");
                double thirst = ResidentNeedTests.Read(world, guard.Id, "need:thirst");
                Assert.That(Math.Abs(hunger - thirst), Is.GreaterThan(.05));
                Assert.That(guard.HungerSatisfaction, Is.EqualTo(hunger).Within(1e-6));
                world = Reload(ResidentNeedTests.Save(world), world);
                Assert.That(world.Campaign.Guards.First(g => g.Id == guard.Id).HungerSatisfaction, Is.EqualTo(hunger).Within(1e-6));
            }
            finally { Object.DestroyImmediate(drink); Object.DestroyImmediate(activity); }
        }

        [Test]
        public static void AssistedChildUsesOnlyRemainingSleepTimeAndCancelsAnUnsafeBed()
        {
            var world = CustomerRestContractTests.Create(suppliedBed: true);
            const string child = "audit-child", other = "audit-other-parent", bed = "child-bed";
            foreach (string id in new[] { child, other })
            {
                Assert.That(world.Construction.Workforce.TryAdd(id, new CellCoord(1, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(id), Is.True);
            }
            Assert.That(world.Construction.Workforce.SetPaused(other, true), Is.True);
            Assert.That(world.Construction.Workforce.SetPaused(ResidentNeedTests.Person, false), Is.True);
            var saved = ResidentNeedTests.Save(world);
            saved.construction.workers.Single(row => row.id == child).body.ageYears = 0;
            saved.residents.parentage = new[] { new SavedParents { child = child, parent = ResidentNeedTests.Person, otherParent = other } };
            saved.residents.actors.Single(row => row.id == ResidentNeedTests.Person).needs.Single(need => need.id == "need:sleep").value = 1;
            world = Reload(saved, world);
            Assert.That(world.Facilities.TryPlaceForSetup(bed, "supply-bed-type", new CellCoord(8, 0), 0, out var reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem(bed, "drinking-water", 1), Is.True);
            Until(world, () => ResidentNeedTests.Read(world, child, "need:sleep") > .01);
            saved = ResidentNeedTests.Save(world);
            double duration, relief;
            using (var data = new SerializedObject(AssetDatabase.LoadAssetAtPath<ResidentFacilityUseSO>(Folder + "Bed use.asset")))
            { duration = data.FindProperty("seconds").floatValue; relief = data.FindProperty("relief").floatValue; }
            saved.medical.childcare.Single(row => row.child == child).elapsed = duration - .05;
            saved.residents.actors.Single(row => row.id == child).needs.Single(need => need.id == "need:sleep").value = .8;
            world = Reload(saved, world);
            var unfinished = ResidentNeedTests.Save(world);
            world.Tick(.1, Air);
            Assert.That(ResidentNeedTests.Read(world, child, "need:sleep"), Is.EqualTo(.8 + relief * .05 / duration).Within(1e-6));
            Assert.That(world.Facilities.TryGetSnapshot(bed, out var service), Is.True);
            Assert.That(service.OccupiedSeats, Is.Zero);
            Assert.That(service.Inventory.Count("drinking-water"), Is.Zero);
            // Keep this branch well before completion so releasing the bed proves interruption.
            unfinished.medical.childcare.Single(row => row.child == child).elapsed = 0;
            world = Reload(unfinished, world);
            Assert.That(world.Environment.TryAddDebugValue(EnvironmentChannels.ToxicGas, new CellCoord(8, 0), 75, out _, out var failure), Is.True, failure);
            world.Tick(.1, Air);
            Assert.That(ResidentNeedTests.Read(world, child, "need:sleep"), Is.EqualTo(.8).Within(1e-6));
            Assert.That(world.Facilities.TryGetSnapshot(bed, out service), Is.True);
            Assert.That(service.OccupiedSeats, Is.Zero);
            Assert.That(service.Inventory.Count("drinking-water"), Is.Zero);
        }

        [Test]
        public static void GuardUsesOnlyTheRemainingSleepTime()
        {
            FortressSiteSO fort = null;
            WorldMapGenerationSO map = null;
            var restTree = ScriptableObject.CreateInstance<CharacterRoleTreeSO>();
            try
            {
                using (var data = new SerializedObject(restTree))
                {
                    var branches = data.FindProperty("branches");
                    branches.arraySize = 3;
                    branches.GetArrayElementAtIndex(0).intValue = (int)CharacterActionKind.Eat;
                    branches.GetArrayElementAtIndex(1).intValue = (int)CharacterActionKind.Rest;
                    branches.GetArrayElementAtIndex(2).intValue = (int)CharacterActionKind.Patrol;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                var world = ResidentNeedTests.World(data =>
                {
                    ResidentNeedTests.HoldNeedsAtFraction(data);
                    ResidentNeedTests.ConfigureNeed(data, "need:sleep", .1f, 0);
                    data.FindProperty("maxBreakdownChance").floatValue = 0;
                    data.FindProperty("guardTree").objectReferenceValue = restTree;
                }, data =>
                {
                    fort = ResidentNeedTests.CloneRegionalFort(data, ExpeditionContractTests.Fort, out map);
                    using var settings = new SerializedObject(fort);
                    var posts = settings.FindProperty("guardPosts");
                    posts.arraySize = 1;
                    var post = posts.GetArrayElementAtIndex(0);
                    post.FindPropertyRelative("entrance").stringValue = ExpeditionContractTests.Lower;
                    post.FindPropertyRelative("sight").intValue = 3;
                    post.FindPropertyRelative("stepSeconds").floatValue = .2f;
                    post.FindPropertyRelative("dwellSeconds").floatValue = .4f;
                    post.FindPropertyRelative("hasBed").boolValue = true;
                    post.FindPropertyRelative("bed").vector2IntValue = settings.FindProperty("diningCell").vector2IntValue;
                    var patrol = post.FindPropertyRelative("patrol");
                    patrol.arraySize = 2;
                    patrol.GetArrayElementAtIndex(0).vector2IntValue = settings.FindProperty("patrolStart").vector2IntValue;
                    patrol.GetArrayElementAtIndex(1).vector2IntValue = settings.FindProperty("patrolEnd").vector2IntValue;
                    settings.ApplyModifiedPropertiesWithoutUndo();
                }, regional: true);
                Assert.That(world.Campaign.TryDepart(ExpeditionContractTests.Fort, new[] { ResidentNeedTests.Person }, ExpeditionMode.Direct, out var reason), Is.True, reason);
                Until(world, () => world.Campaign.Phase == ExpeditionPhase.Siege);
                Until(world, () => world.Campaign.Guards.Any(guard => guard.Activity == ExpeditionGuardActivity.Resting));
                string id = world.Campaign.Guards.Single(guard => guard.Activity == ExpeditionGuardActivity.Resting).Id;
                var saved = ResidentNeedTests.Save(world);
                double duration, relief;
                using (var data = new SerializedObject(AssetDatabase.LoadAssetAtPath<ResidentFacilityUseSO>(Folder + "Bed use.asset")))
                { duration = data.FindProperty("seconds").floatValue; relief = data.FindProperty("relief").floatValue; }
                saved.campaign.guards.Single(guard => guard.actor == id).restElapsed = duration - .05;
                saved.residents.visitors.Single(row => row.id == id).needs.Single(need => need.id == "need:sleep").value = .8;
                world = Reload(saved, world);
                world.Tick(.1, Air);
                Assert.That(ResidentNeedTests.Read(world, id, "need:sleep"), Is.EqualTo(.8 + relief * .05 / duration).Within(1e-6));
                Assert.That(world.Campaign.Guards.Single(guard => guard.Id == id).Activity, Is.Not.EqualTo(ExpeditionGuardActivity.Resting));
            }
            finally { Object.DestroyImmediate(restTree); Object.DestroyImmediate(fort); if (map) Object.DestroyImmediate(map); }
        }

        private static SavedResidentFact Fact(long id, string detail) => new() { id = id, kind = "journal:plunder", subject = ResidentNeedTests.Person,
            detail = detail, x = 1, y = 0, personReferencesRecorded = true };
        private static GridWorld Reload(GridWorldSaveData saved, GridWorld world)
        {
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out var reason), Is.True, reason);
            return loaded;
        }
        private static void Until(GridWorld world, Func<bool> condition)
        {
            for (int i = 0; i < 1200 && !condition(); i++) world.Tick(.1, Air);
            Assert.That(condition(), Is.True);
        }
    }
}
