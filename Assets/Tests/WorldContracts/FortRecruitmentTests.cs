using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.Tests.WorldContracts
{
    public static class FortRecruitmentTests
    {
        private const string Site = HexCampaignTests.Fort;
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        public static GridWorld CreateWorld(int initialWeapons = 3, int manpower = 3, int food = 100,
            int foodPerRecruit = 2, float trainingSeconds = 2, int additionalPersonnel = 2, bool raid = false, string recruitSpeciesId = null, bool withClothing = false, int equipmentCapacity = 8)
        {
            var temporary = new List<Object>();
            T Clone<T>(T original) where T : Object
            { Assert.That(original, Is.Not.Null); var copy = Object.Instantiate(original); temporary.Add(copy); return copy; }
            try
            {
                var catalog = Clone(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(
                    "Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
                using var settings = new SerializedObject(catalog);
                settings.FindProperty("encounters").objectReferenceValue = null;
                var regionalMap = (WorldMapGenerationSO)settings.FindProperty("worldMapGeneration").objectReferenceValue;
                var fort = Clone(CampaignContentCompiler.EnumerateFortSites(regionalMap).Single(site => site.Id == Site));
                using var values = new SerializedObject(fort);
                var garrison = values.FindProperty("garrisonProfile").objectReferenceValue;
                Assert.That(garrison, Is.Not.Null);
                using var roster = new SerializedObject(garrison);
                var units = roster.FindProperty("units");
                int personnel = 0;
                for (int i = 0; i < units.arraySize; i++)
                    personnel += units.GetArrayElementAtIndex(i).FindPropertyRelative("count").intValue;
                var first = units.GetArrayElementAtIndex(0);
                var recruitSpecies = (CharacterSpeciesSO)first.FindPropertyRelative("species").objectReferenceValue;
                if (recruitSpeciesId != null)
                {
                    var registeredSpecies = settings.FindProperty("species");
                    var matches = new List<CharacterSpeciesSO>();
                    for (int i = 0; i < registeredSpecies.arraySize; i++)
                    {
                        var candidate = registeredSpecies.GetArrayElementAtIndex(i).objectReferenceValue as CharacterSpeciesSO;
                        if (candidate && candidate.Id == recruitSpeciesId) matches.Add(candidate);
                    }
                    Assert.That(matches.Count, Is.EqualTo(1), "Expected exactly one registered recruitment species: " + recruitSpeciesId);
                    recruitSpecies = matches.Single();
                }
                Assert.That(recruitSpecies, Is.Not.Null, "The garrison must explicitly name its species.");
                var originalProfile = values.FindProperty("recruitmentProfile").objectReferenceValue;
                Assert.That(originalProfile, Is.Not.Null);
                using var originalRecruitment = new SerializedObject(originalProfile);
                var profile = ScriptableObject.CreateInstance<FortRecruitmentProfileSO>(); temporary.Add(profile);
                using (var recruitment = new SerializedObject(profile))
                {
                    recruitment.FindProperty("id").stringValue = originalRecruitment.FindProperty("id").stringValue;
                    recruitment.FindProperty("species").objectReferenceValue = recruitSpecies;
                    recruitment.FindProperty("postEntryId").stringValue = first.FindPropertyRelative("postEntryId").stringValue;
                    recruitment.FindProperty("weapon").objectReferenceValue = first.FindPropertyRelative("equipment").GetArrayElementAtIndex(0).objectReferenceValue;
                    recruitment.FindProperty("equipmentCapacity").intValue = equipmentCapacity;
                    if (withClothing)
                    {
                        var clothing=recruitment.FindProperty("additionalEquipment");clothing.arraySize=2;
                        clothing.GetArrayElementAtIndex(0).objectReferenceValue=AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Equipment/Underwear item.asset");
                        clothing.GetArrayElementAtIndex(1).objectReferenceValue=AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Equipment/Shirt item.asset");
                    }
                    recruitment.FindProperty("initialWeapons").intValue = initialWeapons;
                    recruitment.FindProperty("manpower").intValue = manpower;
                    recruitment.FindProperty("foodPerRecruit").intValue = foodPerRecruit;
                    recruitment.FindProperty("trainingSeconds").floatValue = trainingSeconds;
                    recruitment.FindProperty("targetGarrison").intValue = personnel + additionalPersonnel;
                    recruitment.ApplyModifiedPropertiesWithoutUndo();
                }
                values.FindProperty("recruitmentProfile").objectReferenceValue = profile;
                values.FindProperty("startingRations").intValue = food;
                values.ApplyModifiedPropertiesWithoutUndo();
                // Both map compilation and scenario relations use the same authored fortress object.
                var map = Clone((WorldMapGenerationSO)settings.FindProperty("worldMapGeneration").objectReferenceValue);
                settings.FindProperty("worldMapGeneration").objectReferenceValue = map;
                using (var mapValues = new SerializedObject(map))
                {
                    if (raid) mapValues.FindProperty("secondsPerStep").floatValue = .1f;
                    var placements = mapValues.FindProperty("placements");
                    for (int i = 0; i < placements.arraySize; i++)
                    {
                        var site = placements.GetArrayElementAtIndex(i).FindPropertyRelative("site");
                        if (((WorldSiteSO)site.objectReferenceValue).Id == Site) site.objectReferenceValue = fort;
                    }
                    mapValues.ApplyModifiedPropertiesWithoutUndo();
                }
                var routeCopies = new Dictionary<RaidRouteSO, RaidRouteSO>();
                RaidRouteSO RecruitmentRoute(RaidRouteSO original)
                {
                    using var originalValues = new SerializedObject(original);
                    if (((WorldSiteSO)originalValues.FindProperty("origin").objectReferenceValue).Id != Site) return original;
                    if (routeCopies.TryGetValue(original, out var existing)) return existing;
                    var copy = Clone(original);
                    using var routeValues = new SerializedObject(copy);
                    routeValues.FindProperty("origin").objectReferenceValue = fort;
                    routeValues.ApplyModifiedPropertiesWithoutUndo(); routeCopies.Add(original, copy); return copy;
                }
                var mainRoute = settings.FindProperty("raidRoute");
                if (mainRoute.objectReferenceValue) mainRoute.objectReferenceValue = RecruitmentRoute((RaidRouteSO)mainRoute.objectReferenceValue);
                var scenario = Clone((CampaignScenarioSO)settings.FindProperty("campaignScenario").objectReferenceValue);
                settings.FindProperty("campaignScenario").objectReferenceValue = scenario;
                using (var campaign = new SerializedObject(scenario))
                {
                    campaign.FindProperty("map").objectReferenceValue = map;
                    var sources = campaign.FindProperty("sources");
                    if (raid) sources.arraySize = 1;
                    for (int i = 0; i < sources.arraySize; i++)
                    {
                        var source = Clone((RaidSourceSO)sources.GetArrayElementAtIndex(i).objectReferenceValue);
                        sources.GetArrayElementAtIndex(i).objectReferenceValue = source;
                        using var sourceValues = new SerializedObject(source);
                        var route = sourceValues.FindProperty("route");
                        route.objectReferenceValue = RecruitmentRoute((RaidRouteSO)route.objectReferenceValue);
                        sourceValues.FindProperty("initialDelay").doubleValue = raid ? trainingSeconds + 3 : 10000;
                        if (raid)
                        {
                            // This fixture trains ordinary armed guards, not construction specialists.
                            // Its immutable raid definition must describe those same actual people.
                            var originalInvader=(InvaderBlueprintSO)sourceValues.FindProperty("invader").objectReferenceValue;
                            var invader=Clone(originalInvader);
                            using(var troop=new SerializedObject(invader))
                            {
                                troop.FindProperty("humanTraining").objectReferenceValue=null;
                                troop.FindProperty("species").objectReferenceValue=recruitSpecies;
                                var kit=troop.FindProperty("equipment");kit.arraySize=withClothing?3:1;
                                kit.GetArrayElementAtIndex(0).objectReferenceValue=first.FindPropertyRelative("equipment").GetArrayElementAtIndex(0).objectReferenceValue;
                                if(withClothing)
                                {
                                    kit.GetArrayElementAtIndex(1).objectReferenceValue=AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Equipment/Underwear item.asset");
                                    kit.GetArrayElementAtIndex(2).objectReferenceValue=AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Equipment/Shirt item.asset");
                                }
                                troop.ApplyModifiedPropertiesWithoutUndo();
                            }
                            var kinds=settings.FindProperty("invaders");bool replaced=false;
                            for(int k=0;k<kinds.arraySize;k++)if(kinds.GetArrayElementAtIndex(k).objectReferenceValue==originalInvader)
                            {kinds.GetArrayElementAtIndex(k).objectReferenceValue=invader;replaced=true;}
                            Assert.That(replaced,Is.True,"The actual raid definition must be registered in the fixture catalog.");
                            sourceValues.FindProperty("invader").objectReferenceValue=invader;
                            sourceValues.FindProperty("count").intValue = personnel + additionalPersonnel;
                            sourceValues.FindProperty("retainedGuards").intValue = 0;
                            sourceValues.FindProperty("preparationWork").doubleValue = .2;
                            sourceValues.FindProperty("repeatInterval").doubleValue = 10000;
                            sourceValues.FindProperty("admissionInterval").doubleValue = .1;
                            sourceValues.FindProperty("objective").objectReferenceValue = AssetDatabase.FindAssets("t:WarehousePlunderObjectiveSO")
                                .Select(AssetDatabase.GUIDToAssetPath).Select(AssetDatabase.LoadAssetAtPath<RaidObjectiveSO>)
                                .Single(objective => objective.Id == "warehouse-raid");
                        }
                        sourceValues.ApplyModifiedPropertiesWithoutUndo();
                    }
                    campaign.FindProperty("effects").arraySize = 0;
                    var goals = campaign.FindProperty("goals");
                    for (int i = 0; i < goals.arraySize; i++)
                    {
                        var original = (CampaignGoalSO)goals.GetArrayElementAtIndex(i).objectReferenceValue;
                        using var originalValues = new SerializedObject(original);
                        if (((WorldSiteSO)originalValues.FindProperty("site").objectReferenceValue).Id != Site) continue;
                        var goal = Clone(original); goals.GetArrayElementAtIndex(i).objectReferenceValue = goal;
                        using var goalValues = new SerializedObject(goal);
                        goalValues.FindProperty("site").objectReferenceValue = fort;
                        goalValues.ApplyModifiedPropertiesWithoutUndo();
                    }
                    campaign.FindProperty("pacing").objectReferenceValue = null;
                    campaign.ApplyModifiedPropertiesWithoutUndo();
                }
                settings.ApplyModifiedPropertiesWithoutUndo();
                var world = catalog.CreateNewGame(24, 12, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 111,
                    naturalEnvironment: new NaturalEnvironmentSetup(new DungeonStory.World.Liquids.LiquidDefinition("water",100,20,.1),
                        Array.Empty<DungeonStory.World.Liquids.LiquidCellVolume>(),Array.Empty<DungeonStory.World.ResourceSites.ResourceSiteDefinition>(),Array.Empty<DungeonStory.World.ResourceSites.ResourceSitePlacement>()));
                if (raid)
                {
                    Assert.That(world.Facilities.TryPlaceForSetup("campaign-store", "warehouse", new CellCoord(6, 0), 0, out var reason), Is.True, reason);
                    Assert.That(world.Facilities.TryDepositItem("campaign-store", "wood", 6), Is.True);
                }
                return world;
            }
            finally { foreach (var asset in temporary) Object.DestroyImmediate(asset); }
        }

        private static FortRecruitmentView Read(GridWorld world)
        { Assert.That(world.GarrisonRecruitment.TryRead(Site, out var view), Is.True); return view; }
        private static SavedFortGarrison Garrison(GridWorldSaveData saved) =>
            saved.campaign.fort == Site ? saved.campaign : saved.campaign.otherGarrisons.Single(g => g.fort == Site);
        private static GridWorld Start(int additionalPersonnel = 1)
        { var world = CreateWorld(additionalPersonnel: additionalPersonnel); world.Tick(.1, Air); return world; }
        private static void Until(GridWorld world, Func<bool> condition, string message)
        {
            for (int i = 0; i < 2400 && !condition(); i++) world.Tick(.1, Air);
            Assert.That(condition(), Is.True, message);
        }

        [Test]
        public static void TrainedRecruitTravelsEntersAndReturnsWithTheSameBodyAndPhysicalWeapon()
        {
            var world = CreateWorld(additionalPersonnel: 1, raid: true);
            world.Tick(.1, Air);
            var training = Garrison(world.CaptureCheckpoint(false)).recruitment;
            string actor = training.actor, weapon = training.weapon;
            world.Tick(2, Air);
            Assert.That(Garrison(world.CaptureCheckpoint(false)).guards.Count(g => g.actor == actor), Is.EqualTo(1));
            Until(world, () => world.CaptureCheckpoint(false).travel.parties.Any(p => p.members.Contains(actor)),
                "The newly trained person must depart through the real travel owner.");
            var departing = ResidentNeedTests.Save(world);
            Assert.That(departing.defense.raidSchedule.Single().roster.Single().recruitment,Is.Null.Or.Empty);
            Assert.That(departing.defense.raidReceipts.Single().roster.Single().recruitment,Is.Null.Or.Empty);
            var malformed = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(departing));
            malformed.defense.raidSchedule.Single().roster.Single().recruitment = " ";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(malformed,world,out _,out var invalidRoster),Is.False);
            Assert.That(invalidRoster,Does.Contain("Invalid raid roster entry"));
            world = HexCampaignTests.Reload(world);
            Until(world, () => Enumerable.Range(0, world.Defense.ActiveCount).Any(i => world.Defense.ReadInvader(i).CharacterId == actor),
                "The same recruit must actually enter the home defense simulation.");
            Assert.That(world.Bodies.TryReadPart(actor, "arm:left", out var healthy), Is.True);
            Assert.That(world.Bodies.TryInjure(actor, "arm:left", 2), Is.True);
            Assert.That(world.Bodies.TryReadPart(actor, "arm:left", out var injured), Is.True);
            Assert.That(injured.Health, Is.LessThan(healthy.Health));
            double woundedHealth = injured.Health;
            world = HexCampaignTests.Reload(world);
            Assert.That(world.Bodies.TryReadPart(actor, "arm:left", out var restored), Is.True);
            Assert.That(restored.Health, Is.EqualTo(woundedHealth));
            Until(world, () => !world.Defense.RaidInProgress &&
                Garrison(world.CaptureCheckpoint(false)).guards.Any(g => g.actor == actor && g.awayPlan == 0),
                "The same surviving recruit must return to its source garrison.");
            var end = world.CaptureCheckpoint(false);
            Assert.That(end.fortBodies.Count(b => b.id == actor), Is.EqualTo(1));
            Assert.That(end.itemInstances.Count(i => i.id == weapon), Is.EqualTo(1));
            Assert.That(end.loadout.equipped.Count(e => e.actor == actor && e.instance == weapon), Is.EqualTo(1));
            Assert.That(world.Bodies.TryReadPart(actor, "arm:left", out var returned), Is.True);
            Assert.That(returned.Health, Is.LessThan(healthy.Health), "Return must retain the wound rather than replace the body.");
            Assert.That(world.Residents.GetRecentActivity(actor).Where(e => e.Description.Contains("주둔 거점으로 귀환했다")).Sum(e => e.Count), Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(actor).Where(e => e.Description.Contains("훈련을 마치고")).Sum(e => e.Count), Is.EqualTo(1));
        }

        [Test]
        public static void CancellingClothedTrainingReturnsEveryPhysicalReservation()
        {
            var world=CreateWorld(initialWeapons:1,manpower:1,withClothing:true);world.Tick(.1,Air);
            var before=world.CaptureCheckpoint(false);var training=Garrison(before).recruitment;
            var ids=new[]{training.weapon}.Concat(training.equipment).ToArray();
            Assert.That(ids.Length,Is.EqualTo(3));
            Assert.That(world.GarrisonRecruitment.TrySetPaused(Site,true,out var reason),Is.True,reason);
            var after=world.CaptureCheckpoint(false);
            foreach(string id in ids)
            {var row=after.itemInstances.Single(item=>item.id==id);Assert.That(row.container,Is.EqualTo("fort-armory:"+Site));Assert.That(row.reservation,Is.Null.Or.Empty);}
            Assert.That(after.fortBodies.Any(row=>row.id==training.actor),Is.False);
        }

        [TestCase(8, true)]
        [TestCase(1, false)]
        public static void ClothingUsesTheSameFiniteReservedInstancesAcrossTrainingReloadOrRefusedCapacity(int capacity,bool succeeds)
        {
            var world=CreateWorld(initialWeapons:1,manpower:1,withClothing:true,equipmentCapacity:capacity);
            world.Tick(.1,Air);var initial=Read(world);
            var before=world.CaptureCheckpoint(false);var training=Garrison(before).recruitment;
            Assert.That(training.equipment.Length,Is.EqualTo(2));
            var ids=new[]{training.weapon}.Concat(training.equipment).ToArray();
            foreach(string id in ids)Assert.That(before.itemInstances.Single(row=>row.id==id).reservation,Is.Not.Empty);
            world=HexCampaignTests.Reload(world);
            Assert.That(Garrison(world.CaptureCheckpoint(false)).recruitment.equipment,Is.EqualTo(training.equipment));
            world.Tick(2,Air);var after=world.CaptureCheckpoint(false);
            foreach(string id in ids)Assert.That(after.itemInstances.Count(row=>row.id==id),Is.EqualTo(1));
            if(succeeds)
            {
                Assert.That(Read(world).Personnel,Is.EqualTo(initial.Personnel+1));
                Assert.That(after.loadout.equipped.Where(row=>row.actor==training.actor).Select(row=>row.instance),Is.EquivalentTo(ids));
                foreach(string id in ids)Assert.That(after.itemInstances.Single(row=>row.id==id).container,Is.EqualTo("character:"+training.actor));
                world=HexCampaignTests.Reload(world);
                Assert.That(world.CaptureCheckpoint(false).loadout.equipped.Where(row=>row.actor==training.actor).Select(row=>row.instance),Is.EquivalentTo(ids));
            }
            else
            {
                Assert.That(Read(world).Personnel,Is.EqualTo(initial.Personnel));
                Assert.That(Read(world).Manpower,Is.EqualTo(initial.Manpower));
                Assert.That(after.fortBodies.Any(row=>row.id==training.actor),Is.False);
                foreach(string id in ids)
                {var row=after.itemInstances.Single(item=>item.id==id);Assert.That(row.container,Is.EqualTo("fort-armory:"+Site));Assert.That(row.reservation,Is.Null.Or.Empty);}
            }
        }

        [Test]
        public static void TrainingReservesPhysicalWeaponAndCreditsNothingBeforeCompletion()
        {
            var world = Start(); var start = Read(world);
            Assert.That(start.InProgress, Is.EqualTo(1));
            Assert.That(start.Elapsed, Is.Zero); Assert.That(start.Duration, Is.EqualTo(2));
            Assert.That(start.Weapons, Is.EqualTo(2)); Assert.That(start.Manpower, Is.EqualTo(3));
            var saved = world.CaptureCheckpoint(false); var active = Garrison(saved).recruitment;
            Assert.That(active.actor, Is.EqualTo(start.Trainee));
            Assert.That(saved.itemInstances.Count(i => i.id == active.weapon && !string.IsNullOrEmpty(i.reservation)), Is.EqualTo(1));
            Assert.That(saved.fortBodies.Any(b => b.id == start.Trainee), Is.False);
            world.Tick(1, Air); var midway = Read(world);
            Assert.That(midway.Personnel, Is.EqualTo(start.Personnel));
            Assert.That(midway.Manpower, Is.EqualTo(start.Manpower));
            Assert.That(midway.Food, Is.EqualTo(start.Food));
            Assert.That(midway.Elapsed, Is.EqualTo(1).Within(1e-8));
        }

        [Test]
        public static void CompletionIssuesTheSameWeaponAndRecordsOneRealRecruit()
        {
            var world = Start(); var start = Read(world);
            var before = world.CaptureCheckpoint(false); var training = Garrison(before).recruitment;
            string actor = training.actor, weapon = training.weapon;
            world.Tick(2, Air); var end = Read(world); var saved = world.CaptureCheckpoint(false);
            Assert.That(end.Personnel, Is.EqualTo(start.Personnel + 1));
            Assert.That(end.Food, Is.EqualTo(start.Food - 2)); Assert.That(end.Manpower, Is.EqualTo(2));
            Assert.That(end.InProgress, Is.Zero);
            Assert.That(Garrison(saved).guards.Count(g => g.actor == actor), Is.EqualTo(1));
            Assert.That(saved.fortBodies.Count(b => b.id == actor), Is.EqualTo(1));
            Assert.That(saved.itemInstances.Select(i => i.id), Is.EquivalentTo(before.itemInstances.Select(i => i.id)));
            Assert.That(saved.loadout.equipped.Count(e => e.actor == actor && e.instance == weapon), Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(actor).Where(e => e.Description.Contains("훈련을 마치고")).Sum(e => e.Count), Is.EqualTo(1));
        }

        [Test]
        public static void PauseCancelsTrainingAndReleasesInputsWithoutCreatingAPerson()
        {
            var world = Start(); var start = Read(world);
            string weapon = Garrison(world.CaptureCheckpoint(false)).recruitment.weapon;
            world.Tick(.8, Air);
            Assert.That(world.GarrisonRecruitment.TrySetPaused(Site, true, out var reason), Is.True, reason);
            world.Tick(3, Air); var paused = Read(world);
            Assert.That(paused.Paused, Is.True); Assert.That(paused.InProgress, Is.Zero);
            Assert.That(paused.Elapsed, Is.Zero); Assert.That(paused.Personnel, Is.EqualTo(start.Personnel));
            Assert.That(paused.Weapons, Is.EqualTo(3)); Assert.That(paused.Food, Is.EqualTo(start.Food));
            Assert.That(paused.Manpower, Is.EqualTo(3));
            Assert.That(world.IndividualItems.TryRead(weapon, out var released), Is.True);
            Assert.That(released.Reserved, Is.False);
            Assert.That(world.GarrisonRecruitment.TrySetPaused(Site, false, out reason), Is.True, reason);
            world.Tick(.1, Air); Assert.That(Read(world).Elapsed, Is.Zero);
            world.Tick(2, Air); Assert.That(Read(world).Personnel, Is.EqualTo(start.Personnel + 1));
        }

        [Test]
        public static void MidTrainingAndCompletedReloadPreserveIdentitiesAndDoNotRepeatCompletion()
        {
            var world = Start(); var initial = Read(world);
            world.Tick(.8, Air);
            var before = world.CaptureCheckpoint(false); var active = Garrison(before).recruitment;
            string actor = active.actor, weapon = active.weapon;
            world = HexCampaignTests.Reload(world);
            Assert.That(Read(world).Elapsed, Is.EqualTo(.8).Within(1e-8)); Assert.That(Read(world).Trainee, Is.EqualTo(actor));
            Assert.That(Garrison(world.CaptureCheckpoint(false)).recruitment.weapon, Is.EqualTo(weapon));
            world.Tick(1.2, Air); world = HexCampaignTests.Reload(world); world.Tick(.2, Air);
            var end = Read(world); var saved = world.CaptureCheckpoint(false);
            Assert.That(end.Personnel, Is.EqualTo(initial.Personnel + 1));
            Assert.That(end.Manpower, Is.EqualTo(2)); Assert.That(end.Food, Is.EqualTo(initial.Food - 2));
            Assert.That(saved.itemInstances.Select(i => i.id), Is.EquivalentTo(before.itemInstances.Select(i => i.id)));
            Assert.That(saved.loadout.equipped.Count(e => e.actor == actor && e.instance == weapon), Is.EqualTo(1));
            Assert.That(world.Residents.GetRecentActivity(actor).Where(e => e.Description.Contains("훈련을 마치고")).Sum(e => e.Count), Is.EqualTo(1));
        }

        [TestCase(0, 3, 100, "무기")]
        [TestCase(3, 0, 100, "징집")]
        [TestCase(3, 3, 0, "식량")]
        public static void MissingInputsWaitWithoutGeneratingPersonnel(int weapons, int manpower, int food, string expectedReason)
        {
            var world = CreateWorld(initialWeapons: weapons, manpower: manpower, food: food);
            world.Tick(.1, Air); var before = Read(world); world.Tick(3, Air); var after = Read(world);
            Assert.That(after.InProgress, Is.Zero); Assert.That(after.Personnel, Is.EqualTo(before.Personnel));
            Assert.That(after.Weapons, Is.EqualTo(weapons)); Assert.That(after.Manpower, Is.EqualTo(manpower));
            Assert.That(after.Reason, Does.Contain(expectedReason));
        }

        [Test]
        public static void RefillTrainsOneAtATimeAndStopsAtTheAuthoredTarget()
        {
            var world = Start(additionalPersonnel: 2); var start = Read(world);
            world.Tick(2, Air);
            Assert.That(Read(world).Personnel, Is.EqualTo(start.Personnel + 1));
            world.Tick(.1, Air); Assert.That(Read(world).InProgress, Is.EqualTo(1));
            world.Tick(2, Air); world.Tick(.1, Air); var end = Read(world);
            Assert.That(end.Personnel, Is.EqualTo(start.Target)); Assert.That(end.InProgress, Is.Zero);
            Assert.That(end.Weapons, Is.EqualTo(1)); Assert.That(end.Manpower, Is.EqualTo(1));
            world.Tick(2, Air); Assert.That(Read(world).Personnel, Is.EqualTo(end.Personnel));
            Assert.That(Read(world).InProgress, Is.Zero);
        }

        [Test]
        public static void UnrepresentableWorkTimeIsRejectedBeforeStartingTraining()
        {
            var world = CreateWorld();
            Assert.Throws<ArgumentOutOfRangeException>(() => world.Tick(double.MaxValue, Air));
            Assert.That(world.GarrisonRecruitment.TryRead(Site, out _), Is.False);
        }

        [Test]
        public static void SavingBeforeTheFirstTickKeepsTheSameProvisionedDepot()
        {
            var world = CreateWorld(additionalPersonnel: 1);
            var before = world.CaptureCheckpoint(false);
            var ids = before.itemInstances.Select(i => i.id).ToArray();
            world = HexCampaignTests.Reload(world);
            world.Tick(.1, Air);
            Assert.That(Read(world).InProgress, Is.EqualTo(1));
            Assert.That(Read(world).Personnel, Is.EqualTo(4));
            Assert.That(world.CaptureCheckpoint(false).itemInstances.Select(i => i.id), Is.EquivalentTo(ids));
        }

        [Test]
        public static void UnknownActiveWeaponIsRejectedWithoutChangingTheLiveTraining()
        {
            var world = Start(); world.Tick(.5, Air); var before = Read(world);
            var saved = ResidentNeedTests.Save(world);
            string originalWeapon = Garrison(saved).recruitment.weapon;
            Garrison(saved).recruitment.weapon = "missing-training-weapon";
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out _, out var reason), Is.False);
            Assert.That(reason, Is.Not.Empty);
            Assert.That(Read(world).Trainee, Is.EqualTo(before.Trainee));
            Assert.That(Read(world).Elapsed, Is.EqualTo(before.Elapsed));
            Assert.That(Garrison(world.CaptureCheckpoint(false)).recruitment.weapon, Is.EqualTo(originalWeapon));
        }
    }
}
