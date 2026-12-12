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
    public static class CapitalSupplyTests
    {
        public const string Capital = "fort:capital-test", Support = "fort:support-test", Scout = "supply-blockade-scout";
        public const string Basic = "basic", Elite = "elite", Siege = "siege";
        private static readonly string[] Programs = { Basic, Elite, Siege };
        private static readonly EnvironmentStepInputs Air = new(20, 70);

        // Inspector authoring followed by the same public catalog assembly used by a new game.
        public static GridWorld CreateWorld(bool raids = false, string escortSpeciesId = null)
        {
            var temporary = new List<Object>();
            T Clone<T>(T original) where T : Object
            { Assert.That(original, Is.Not.Null); var copy = Object.Instantiate(original); temporary.Add(copy); return copy; }
            T New<T>() where T : ScriptableObject
            { var value = ScriptableObject.CreateInstance<T>(); temporary.Add(value); return value; }
            try
            {
                var catalog = Clone(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset"));
                using var settings = new SerializedObject(catalog);
                settings.FindProperty("encounters").objectReferenceValue = null;
                settings.FindProperty("caravanRoutes").arraySize = 0;
                var originalMap = (WorldMapGenerationSO)settings.FindProperty("worldMapGeneration").objectReferenceValue;
                var originalFort = CampaignContentCompiler.EnumerateFortSites(originalMap).Single(site => site.Id == HexCampaignTests.Fort);
                var capital = Clone(originalFort); var support = Clone(originalFort);
                // Keep the generated map's knowledge archive enabled; replace contacts tied to the original sites.
                var information = Clone((InformationSettingsSO)settings.FindProperty("information").objectReferenceValue);
                settings.FindProperty("information").objectReferenceValue = information;
                using (var informationSettings = new SerializedObject(information))
                {
                    informationSettings.FindProperty("profiles").arraySize = 0;
                    var startingSites = informationSettings.FindProperty("startingSites"); startingSites.arraySize = 2;
                    startingSites.GetArrayElementAtIndex(0).objectReferenceValue = capital;
                    startingSites.GetArrayElementAtIndex(1).objectReferenceValue = support;
                    informationSettings.ApplyModifiedPropertiesWithoutUndo();
                }
                using var original = new SerializedObject(originalFort);
                var originalGarrison = (GarrisonProfileSO)original.FindProperty("garrisonProfile").objectReferenceValue;
                using var originalRoster = new SerializedObject(originalGarrison);
                string post = originalRoster.FindProperty("units").GetArrayElementAtIndex(0).FindPropertyRelative("postEntryId").stringValue;
                var species = originalRoster.FindProperty("units").GetArrayElementAtIndex(0).FindPropertyRelative("species").objectReferenceValue;
                Assert.That(species, Is.Not.Null, "The source garrison must explicitly name its species.");
                var escortSpecies = species;
                if (escortSpeciesId != null)
                {
                    var registeredSpecies = settings.FindProperty("species");
                    var matches = new List<CharacterSpeciesSO>();
                    for (int i = 0; i < registeredSpecies.arraySize; i++)
                    {
                        var candidate = registeredSpecies.GetArrayElementAtIndex(i).objectReferenceValue as CharacterSpeciesSO;
                        if (candidate && candidate.Id == escortSpeciesId) matches.Add(candidate);
                    }
                    Assert.That(matches.Count, Is.EqualTo(1), "Expected exactly one registered escort species: " + escortSpeciesId);
                    escortSpecies = matches.Single();
                }
                var weapons = new[] { "spear", "blacksteel-poleaxe", "siege-arbalest" }.Select(key =>
                    AssetDatabase.LoadAssetAtPath<WorldItemSO>("Assets/Settings/World/SandboxContent/Equipment/Weapons/Item weapon_" + key + ".asset")).ToArray();
                foreach (var weapon in weapons) Assert.That(weapon, Is.Not.Null);
                var ration = (WorldItemSO)original.FindProperty("rationItem").objectReferenceValue;
                var profiles = new FortRecruitmentProfileSO[3];
                for (int i = 0; i < profiles.Length; i++)
                {
                    profiles[i] = New<FortRecruitmentProfileSO>();
                    using var profile = new SerializedObject(profiles[i]);
                    profile.FindProperty("id").stringValue = Programs[i];
                    profile.FindProperty("species").objectReferenceValue = species;
                    profile.FindProperty("postEntryId").stringValue = post;
                    profile.FindProperty("weapon").objectReferenceValue = weapons[i];
                    profile.FindProperty("initialWeapons").intValue = 1;
                    profile.FindProperty("equipmentCapacity").intValue = 25;
                    profile.FindProperty("manpower").intValue = 20;
                    profile.FindProperty("foodPerRecruit").intValue = 1;
                    profile.FindProperty("trainingSeconds").floatValue = 2;
                    profile.FindProperty("targetGarrison").intValue = 20;
                    profile.ApplyModifiedPropertiesWithoutUndo();
                }
                var garrison = Clone(originalGarrison);
                using (var roster = new SerializedObject(garrison))
                {
                    var units = roster.FindProperty("units"); units.arraySize = 3;
                    for (int i = 0; i < units.arraySize; i++)
                    {
                        var unit = units.GetArrayElementAtIndex(i);
                        unit.FindPropertyRelative("id").stringValue = Programs[i];
                        unit.FindPropertyRelative("species").objectReferenceValue = species;
                        unit.FindPropertyRelative("postEntryId").stringValue = post;
                        unit.FindPropertyRelative("count").intValue = 1;
                        unit.FindPropertyRelative("equipmentCapacity").intValue = 25;
                        unit.FindPropertyRelative("recruitment").objectReferenceValue = profiles[i];
                        var equipment = unit.FindPropertyRelative("equipment"); equipment.arraySize = 1;
                        equipment.GetArrayElementAtIndex(0).objectReferenceValue = weapons[i];
                    }
                    roster.ApplyModifiedPropertiesWithoutUndo();
                }
                FortEconomyProfileSO Economy(bool local)
                {
                    var asset = New<FortEconomyProfileSO>();
                    using var economy = new SerializedObject(asset);
                    economy.FindProperty("capacity").intValue = 200;
                    var rows = economy.FindProperty("production"); rows.arraySize = local ? 5 : 2;
                    void Recipe(int index, string id, WorldItemSO output, int quantity, int target, FortRecruitmentProfileSO manpower = null)
                    {
                        var row = rows.GetArrayElementAtIndex(index);
                        row.FindPropertyRelative("id").stringValue = id;
                        row.FindPropertyRelative("inputs").arraySize = 0;
                        var outputs = row.FindPropertyRelative("outputs"); outputs.arraySize = output ? 1 : 0;
                        if (output)
                        {
                            outputs.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = output;
                            outputs.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = quantity;
                        }
                        row.FindPropertyRelative("seconds").doubleValue = .8;
                        row.FindPropertyRelative("target").intValue = target;
                        row.FindPropertyRelative("recruitment").objectReferenceValue = manpower;
                        row.FindPropertyRelative("manpower").intValue = manpower ? 1 : 0;
                    }
                    if (local)
                    {
                        Recipe(0, "basic-weapons", weapons[0], 1, 4);
                        Recipe(1, "food", ration, 4, 80);
                        for (int i = 0; i < 3; i++) Recipe(i + 2, "manpower-" + Programs[i], null, 0, 20, profiles[i]);
                    }
                    else { Recipe(0, "elite-weapons", weapons[1], 1, 3); Recipe(1, "siege-weapons", weapons[2], 1, 3); }
                    economy.ApplyModifiedPropertiesWithoutUndo(); return asset;
                }
                var localEconomy = Economy(true); var supportEconomy = Economy(false);
                using (var values = new SerializedObject(capital))
                {
                    values.FindProperty("id").stringValue = Capital;
                    values.FindProperty("label").stringValue = "보급 검증 수도";
                    values.FindProperty("garrisonProfile").objectReferenceValue = garrison;
                    values.FindProperty("recruitmentProfile").objectReferenceValue = profiles[0];
                    var additional = values.FindProperty("recruitmentProfiles"); additional.arraySize = 2;
                    for (int i = 0; i < 2; i++) additional.GetArrayElementAtIndex(i).objectReferenceValue = profiles[i + 1];
                    values.FindProperty("startingRations").intValue = 20;
                    values.FindProperty("economyProfile").objectReferenceValue = localEconomy;
                    values.FindProperty("supplyRoutes").arraySize = 0;
                    values.ApplyModifiedPropertiesWithoutUndo();
                }
                var raidRoute = Clone((RaidRouteSO)settings.FindProperty("raidRoute").objectReferenceValue);
                using var routeSettings = new SerializedObject(raidRoute);
                routeSettings.FindProperty("origin").objectReferenceValue = capital;
                var march = (TravelPartySO)routeSettings.FindProperty("party").objectReferenceValue;
                routeSettings.ApplyModifiedPropertiesWithoutUndo();
                settings.FindProperty("raidRoute").objectReferenceValue = raidRoute;
                var supplies = new FortSupplyRouteSO[2];
                for (int i = 0; i < supplies.Length; i++)
                {
                    supplies[i] = New<FortSupplyRouteSO>();
                    using var supply = new SerializedObject(supplies[i]);
                    supply.FindProperty("id").stringValue = "supply-" + Programs[i + 1];
                    supply.FindProperty("destination").objectReferenceValue = capital;
                    supply.FindProperty("party").objectReferenceValue = march;
                    supply.FindProperty("item").objectReferenceValue = weapons[i + 1];
                    supply.FindProperty("units").intValue = 1;
                    supply.FindProperty("escortSpecies").objectReferenceValue = escortSpecies;
                    supply.FindProperty("interval").doubleValue = 1;
                    supply.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var values = new SerializedObject(support))
                {
                    values.FindProperty("id").stringValue = Support;
                    values.FindProperty("label").stringValue = "보급 검증 생산지";
                    values.FindProperty("recruitmentProfile").objectReferenceValue = null;
                    values.FindProperty("recruitmentProfiles").arraySize = 0;
                    values.FindProperty("economyProfile").objectReferenceValue = supportEconomy;
                    var routes = values.FindProperty("supplyRoutes"); routes.arraySize = 2;
                    for (int i = 0; i < 2; i++) routes.GetArrayElementAtIndex(i).objectReferenceValue = supplies[i];
                    values.ApplyModifiedPropertiesWithoutUndo();
                }
                var map = Clone((WorldMapGenerationSO)settings.FindProperty("worldMapGeneration").objectReferenceValue);
                settings.FindProperty("worldMapGeneration").objectReferenceValue = map;
                using (var mapSettings = new SerializedObject(map))
                {
                    mapSettings.FindProperty("secondsPerStep").floatValue = .3f;
                    mapSettings.FindProperty("settlementPlacements").arraySize = 0;
                    mapSettings.FindProperty("patronRoutes").arraySize = 0;
                    var placements = mapSettings.FindProperty("placements"); placements.arraySize = 2;
                    for (int i = 0; i < 2; i++)
                    {
                        var row = placements.GetArrayElementAtIndex(i);
                        row.FindPropertyRelative("site").objectReferenceValue = i == 0 ? capital : support;
                        row.FindPropertyRelative("minDistance").intValue = i == 0 ? 3 : 1;
                        row.FindPropertyRelative("maxDistance").intValue = i == 0 ? 3 : 1;
                        row.FindPropertyRelative("primaryObjective").boolValue = i == 0;
                    }
                    mapSettings.ApplyModifiedPropertiesWithoutUndo();
                }
                var scenario = Clone((CampaignScenarioSO)settings.FindProperty("campaignScenario").objectReferenceValue);
                settings.FindProperty("campaignScenario").objectReferenceValue = scenario;
                using (var campaign = new SerializedObject(scenario))
                {
                    campaign.FindProperty("map").objectReferenceValue = map;
                    campaign.FindProperty("pacing").objectReferenceValue = null;
                    campaign.FindProperty("effects").arraySize = 0;
                    var sources = campaign.FindProperty("sources");
                    var template = (RaidSourceSO)sources.GetArrayElementAtIndex(0).objectReferenceValue;
                    sources.arraySize = 3;
                    var objective = AssetDatabase.FindAssets("t:WarehousePlunderObjectiveSO").Select(AssetDatabase.GUIDToAssetPath)
                        .Select(AssetDatabase.LoadAssetAtPath<RaidObjectiveSO>).Single(value => value.Id == "warehouse-raid");
                    for (int i = 0; i < sources.arraySize; i++)
                    {
                        var source = Clone(template); sources.GetArrayElementAtIndex(i).objectReferenceValue = source;
                        using var sourceSettings = new SerializedObject(source);
                        sourceSettings.FindProperty("id").stringValue = "raid-" + Programs[i];
                        sourceSettings.FindProperty("route").objectReferenceValue = raidRoute;
                        sourceSettings.FindProperty("recruitment").objectReferenceValue = profiles[i];
                        sourceSettings.FindProperty("objective").objectReferenceValue = objective;
                        sourceSettings.FindProperty("count").intValue = 1;
                        sourceSettings.FindProperty("retainedGuards").intValue = 0;
                        sourceSettings.FindProperty("initialDelay").doubleValue = raids ? 3 : 10000;
                        sourceSettings.FindProperty("repeatInterval").doubleValue = 4;
                        sourceSettings.FindProperty("preparationWork").doubleValue = .2;
                        sourceSettings.FindProperty("admissionInterval").doubleValue = .1;
                        sourceSettings.ApplyModifiedPropertiesWithoutUndo();
                    }
                    var goal = New<CampaignGoalSO>();
                    using (var values = new SerializedObject(goal))
                    { values.FindProperty("site").objectReferenceValue = capital; values.ApplyModifiedPropertiesWithoutUndo(); }
                    var goals = campaign.FindProperty("goals"); goals.arraySize = 1; goals.GetArrayElementAtIndex(0).objectReferenceValue = goal;
                    campaign.ApplyModifiedPropertiesWithoutUndo();
                }
                settings.ApplyModifiedPropertiesWithoutUndo();
                var world = catalog.CreateNewGame(24, 12, new CellData(TerrainKind.Ground, CellArea.Interior), seed: 111);
                Assert.That(world.Construction.Workforce.TryAdd(Scout, new CellCoord(2, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(Scout), Is.True);
                if (raids)
                {
                    Assert.That(world.Facilities.TryPlaceForSetup("supply-target", "warehouse", new CellCoord(6, 0), 0, out var reason), Is.True, reason);
                    Assert.That(world.Facilities.TryDepositItem("supply-target", "wood", 20), Is.True);
                }
                return world;
            }
            finally { foreach (var asset in temporary) Object.DestroyImmediate(asset); }
        }

        private static FortRecruitmentView Read(GridWorld world, string program)
        { Assert.That(world.GarrisonRecruitment.TryRead(Capital, out var view, program), Is.True); return view; }
        private static SavedFortGarrison Garrison(GridWorldSaveData save, string site) =>
            save.campaign.fort == site ? save.campaign : save.campaign.otherGarrisons.Single(value => value.fort == site);
        private static void Tick(GridWorld world, double seconds)
        { for (int i = 0; i < (int)Math.Round(seconds * 10); i++) world.Tick(.1, Air); }
        private static void Until(GridWorld world, Func<bool> condition, string message)
        { for (int i = 0; i < 400 && !condition(); i++) world.Tick(.1, Air); Assert.That(condition(), Is.True, message); }

        [Test]
        public static void LocalProductionAndActualShipmentsFeedThreeIndependentTrainingPrograms()
        {
            var world = CreateWorld();
            Until(world, () => world.Campaign.Supplies.Count == 2 && world.Campaign.Supplies.All(route => route.Delivered > 0) &&
                Programs.All(program => Read(world, program).Personnel >= 3), "All programs must train using local output and real delivered weapons.");
            var saved = world.CaptureCheckpoint(false);
            Assert.That(Garrison(saved, Support).production.All(line => line.recipe.EndsWith("-weapons")), Is.True);
            Assert.That(Garrison(saved, Capital).guards.Where(guard => guard.actor.StartsWith("fort-recruit:"))
                .Select(guard => guard.recruitment).Distinct(), Is.EquivalentTo(Programs));
            Assert.That(saved.itemInstances.Select(item => item.id).Distinct().Count(), Is.EqualTo(saved.itemInstances.Length));
        }

        [Test]
        public static void RaidSourcesDispatchOnlyTheirOwnRecruitmentProgram()
        {
            var world = CreateWorld(raids: true);
            Until(world, () => Garrison(world.CaptureCheckpoint(false), Capital).guards.Count(guard => guard.awayPlan > 0) >= 3,
                "The three authored sources must use real garrison departures.");
            var departed = Garrison(world.CaptureCheckpoint(false), Capital).guards.Where(guard => guard.awayPlan > 0).ToArray();
            foreach (var guard in departed) Assert.That(guard.source, Is.EqualTo("raid-" + guard.recruitment));
            Assert.That(departed.Select(guard => guard.recruitment).Distinct(), Is.EquivalentTo(Programs));
        }

        [Test]
        public static void PausingOneProgramReleasesItsPhysicalWeaponWithoutCancellingOtherTraining()
        {
            var world = CreateWorld(); world.Tick(.1, Air);
            var before = Read(world, Elite);
            Assert.That(before.InProgress, Is.EqualTo(1));
            var state = Garrison(world.CaptureCheckpoint(false), Capital).recruitmentPrograms.Single(program => program.program == Elite);
            Assert.That(world.GarrisonRecruitment.TrySetPaused(Capital, true, out var reason, Elite), Is.True, reason);
            Assert.That(Read(world, Elite).InProgress, Is.Zero);
            Assert.That(Read(world, Elite).Manpower, Is.EqualTo(before.Manpower));
            Assert.That(Read(world, Elite).Food, Is.EqualTo(before.Food));
            Assert.That(world.IndividualItems.TryRead(state.weapon, out var weapon), Is.True);
            Assert.That(weapon.Reserved, Is.False);
            Assert.That(Read(world, Basic).InProgress, Is.EqualTo(1));
            Assert.That(Read(world, Siege).InProgress, Is.EqualTo(1));
        }

        [Test]
        public static void ReloadPreservesMidProductionTrainingAndTransportWithoutDuplicatingCargo()
        {
            var world = CreateWorld();
            Until(world, () => world.Campaign.Supplies.Any(route => route.Party != null), "A real convoy must depart before saving.");
            world.Tick(.1, Air);
            var before = world.CaptureCheckpoint(false);
            Assert.That(Garrison(before, Capital).recruitmentPrograms.Any(program => program.active), Is.True);
            Assert.That(Garrison(before, Capital).production.Any(line => line.active), Is.True);
            string[] parties = world.Campaign.Supplies.Where(route => route.Party != null).Select(route => route.Party).ToArray();
            var restored = HexCampaignTests.Reload(world);
            var after = restored.CaptureCheckpoint(false);
            Assert.That(after.itemInstances.Select(item => (item.id, item.item, item.container, item.reservation, item.destination)),
                Is.EquivalentTo(before.itemInstances.Select(item => (item.id, item.item, item.container, item.reservation, item.destination))));
            foreach (string program in Programs)
            {
                var a = Read(world, program); var b = Read(restored, program);
                Assert.That((b.Personnel, b.Manpower, b.Food, b.InProgress, b.Trainee), Is.EqualTo((a.Personnel, a.Manpower, a.Food, a.InProgress, a.Trainee)));
                Assert.That(b.Elapsed, Is.EqualTo(a.Elapsed).Within(1e-8));
            }
            Assert.That(restored.Campaign.Supplies.Where(route => route.Party != null).Select(route => route.Party), Is.EquivalentTo(parties));
            int delivered = restored.Campaign.Supplies.Sum(route => route.Delivered);
            Until(restored, () => restored.Campaign.Supplies.Sum(route => route.Delivered) > delivered,
                "Restored physical cargo must reach the real destination.");
            Assert.That(restored.CaptureCheckpoint(false).itemInstances.GroupBy(item => item.id).All(group => group.Count() == 1), Is.True);
        }

        [Test]
        public static void BasicRaidDeparturesContinueThroughBlockedReloadWhileSpecialistReplenishmentWaitsForRealDelivery()
        {
            var world = CreateWorld(raids: true); world.Tick(.1, Air);
            void WaitFor(Func<bool> condition, string message)
            {
                for (int i = 0; i < 150 && !condition(); i++) world.Tick(.1, Air);
                Assert.That(condition(), Is.True, message);
            }
            var blockade = world.Campaign.Supplies.First().Path[0];
            Assert.That(world.Campaign.TryDepart(ExpeditionDestination.ForCell(blockade), new[] { Scout }, ExpeditionMode.Travel, out var reason), Is.True, reason);
            WaitFor(() => world.Campaign.Phase == ExpeditionPhase.Waiting && world.Campaign.Supplies.All(route => route.Blocked),
                "The real waiting expedition must close both authored supply routes.");
            Tick(world, 8); // Existing stocks and any convoy already on the road settle before the comparison.
            foreach (string program in new[] { Elite, Siege })
            {
                Assert.That(Read(world, program).Weapons, Is.Zero, program + " must have used its local weapon stock.");
                Assert.That(Read(world, program).InProgress, Is.Zero);
            }
            int delivered = world.Campaign.Supplies.Sum(route => route.Delivered);
            var beforeReload = world.CaptureCheckpoint(false);
            IEnumerable<SavedFortGarrison> Garrisons(GridWorldSaveData saved) =>
                new[] { (SavedFortGarrison)saved.campaign }.Concat(saved.campaign.otherGarrisons ?? Array.Empty<SavedFortGarrison>());
            IEnumerable<SavedFortGuard> Guards(GridWorldSaveData saved) =>
                Garrisons(saved).SelectMany(garrison => garrison.guards ?? Array.Empty<SavedFortGuard>());
            SavedFortRecruitment Recruitment(GridWorldSaveData saved, string program) =>
                Garrison(saved, Capital).recruitmentPrograms.Single(value => value.program == program);
            bool Specialist(SavedFortGuard guard) => guard.recruitment == Elite || guard.recruitment == Siege;
            string Locations(GridWorldSaveData saved) => string.Join(",", Garrisons(saved).SelectMany(garrison =>
                (garrison.guards ?? Array.Empty<SavedFortGuard>()).Where(Specialist).Select(guard => guard.actor + "@" + garrison.fort)).OrderBy(value => value));
            var originalSpecialists = Guards(beforeReload).Where(Specialist).Select(guard => guard.actor).ToHashSet(StringComparer.Ordinal);
            var originalSequences = new[] { Elite, Siege }.ToDictionary(program => program, program => Recruitment(beforeReload, program).sequence);
            var seen = new HashSet<(string Actor, long Plan)>(Garrison(beforeReload, Capital).guards
                .Where(guard => guard.awayPlan > 0).Select(guard => (guard.actor, guard.awayPlan)));
            long sequence = beforeReload.strategicCampaign.sources.Single(source => source.source == "raid-basic").sequence;
            world = HexCampaignTests.Reload(world); world.Tick(.1, Air);
            Assert.That(world.Campaign.Phase, Is.EqualTo(ExpeditionPhase.Waiting));
            Assert.That(world.Campaign.TravelCell, Is.EqualTo(blockade));
            Assert.That(world.Campaign.Supplies.All(route => route.Blocked), Is.True);
            bool newBasicDeparture = false;
            WaitFor(() =>
            {
                var saved = world.CaptureCheckpoint(false);
                foreach (var guard in Garrison(saved, Capital).guards)
                    if (guard.source == "raid-basic" && guard.recruitment == Basic && guard.awayPlan > 0 && seen.Add((guard.actor, guard.awayPlan)))
                        newBasicDeparture = true;
                return newBasicDeparture && saved.strategicCampaign.sources.Single(source => source.source == "raid-basic").sequence > sequence;
            }, "A new accepted basic plan must actually dispatch a real garrison member while specialist supply is blocked.");
            Assert.That(world.Campaign.Supplies.All(route => route.Blocked), Is.True);
            Assert.That(world.Campaign.Supplies.Sum(route => route.Delivered), Is.EqualTo(delivered));
            var blocked = world.CaptureCheckpoint(false);
            var blockedSpecialists = Guards(blocked).Where(Specialist).ToArray();
            Debug.Log("Capital supply specialist locations: before=" + Locations(beforeReload) + "; blocked=" + Locations(blocked));
            Assert.That(blockedSpecialists.Select(guard => guard.actor), Is.EquivalentTo(originalSpecialists),
                "Blocked supply must preserve every specialist identity across all garrisons without completing new specialist training.");
            Assert.That(blockedSpecialists.GroupBy(guard => guard.actor).All(group => group.Count() == 1), Is.True);
            foreach (string program in new[] { Elite, Siege })
            {
                Assert.That(Recruitment(blocked, program).sequence, Is.EqualTo(originalSequences[program]));
                Assert.That(Recruitment(blocked, program).active, Is.False);
            }
            Assert.That(Read(world, Elite).Weapons, Is.Zero); Assert.That(Read(world, Siege).Weapons, Is.Zero);
            // Surviving specialists may return and depart again; the blockade prevents their new weapon-backed replenishment.
            var reopening = Garrison(world.CaptureCheckpoint(false), Capital).guards
                .Where(guard => guard.awayPlan > 0).Select(guard => (guard.actor, guard.awayPlan)).ToHashSet();
            Assert.That(world.Campaign.TryWithdraw(out reason), Is.True, reason);
            var resumedSources = new HashSet<string>(StringComparer.Ordinal);
            WaitFor(() =>
            {
                var saved = world.CaptureCheckpoint(false);
                foreach (var guard in Garrison(saved, Capital).guards)
                    if (guard.awayPlan > 0 && (guard.source == "raid-elite" || guard.source == "raid-siege") &&
                        guard.actor.StartsWith("fort-recruit:", StringComparison.Ordinal) && !originalSpecialists.Contains(guard.actor) &&
                        !reopening.Contains((guard.actor, guard.awayPlan))) resumedSources.Add(guard.source);
                return world.Campaign.Supplies.Sum(route => route.Delivered) > delivered && resumedSources.Count == 2 &&
                    new[] { Elite, Siege }.All(program => Recruitment(saved, program).sequence > originalSequences[program] &&
                        Guards(saved).Any(guard => guard.recruitment == program && guard.actor.StartsWith("fort-recruit:", StringComparison.Ordinal) &&
                            !originalSpecialists.Contains(guard.actor)));
            }, "Reopening must deliver real weapons, train new specialists and leave both actual specialist raid sources operating.");
        }

        [Test]
        public static void IncapacitatedSpecialistsStayDownAfterBlockedReloadWhileANewBasicRaidDeparts()
        {
            var world = CreateWorld(raids: true); world.Tick(.1, Air);
            Assert.That(world.Campaign.TryDepart(ExpeditionDestination.ForCell(world.Campaign.Supplies[0].Path[0]),
                new[] { Scout }, ExpeditionMode.Travel, out var reason), Is.True, reason);
            var wounded = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int step = 0; step < 250 && wounded.Count < 2; step++)
            {
                world.Tick(.1, Air);
                var saved = world.CaptureCheckpoint(false);
                var programs = new[] { (SavedFortGarrison)saved.campaign }.Concat(saved.campaign.otherGarrisons ?? Array.Empty<SavedFortGarrison>())
                    .SelectMany(g => g.guards ?? Array.Empty<SavedFortGuard>()).ToDictionary(g => g.actor, g => g.recruitment);
                for (int i = 0; i < world.Defense.ActiveCount; i++)
                {
                    string actor = world.Defense.ReadInvader(i).CharacterId;
                    if (!programs.TryGetValue(actor, out string program) || (program != Elite && program != Siege) || wounded.ContainsKey(program)) continue;
                    Assert.That(world.Bodies.TryInjure(actor, "leg:left", 100), Is.True);
                    Assert.That(world.Bodies.TryInjure(actor, "leg:right", 100), Is.True);
                    Assert.That(world.Bodies.TryReadVitals(actor, out var vitals) && vitals.IsDowned, Is.True);
                    wounded.Add(program, actor);
                }
            }
            Assert.That(wounded.Count, Is.EqualTo(2), "One actual arriving elite and siege soldier must be incapacitated.");
            Tick(world, 6); // Finish the stock and shipments already committed before the blockade.
            Assert.That(world.Campaign.Supplies.All(route => route.Blocked), Is.True);
            Assert.That(Read(world, Elite).Weapons, Is.Zero); Assert.That(Read(world, Siege).Weapons, Is.Zero);
            var before = Garrison(world.CaptureCheckpoint(false), Capital);
            var seen = before.guards.Where(g => g.awayPlan > 0).Select(g => (g.actor, g.awayPlan)).ToHashSet();
            var sequences = before.recruitmentPrograms.ToDictionary(p => p.program, p => p.sequence);
            world = HexCampaignTests.Reload(world);
            foreach (string actor in wounded.Values)
                Assert.That(world.Bodies.TryReadVitals(actor, out var vitals) && vitals.IsDowned, Is.True, "Same wounded person after restore: " + actor);
            Until(world, () => Garrison(world.CaptureCheckpoint(false), Capital).guards.Any(g =>
                g.source == "raid-basic" && g.awayPlan > 0 && !seen.Contains((g.actor, g.awayPlan))),
                "A new basic soldier must actually depart while the two specialists remain down and supplies are blocked.");
            foreach (string actor in wounded.Values)
                Assert.That(world.Bodies.TryReadVitals(actor, out var vitals) && vitals.IsDowned, Is.True);
            var after = Garrison(world.CaptureCheckpoint(false), Capital);
            foreach (string program in new[] { Elite, Siege })
                Assert.That(after.recruitmentPrograms.Single(p => p.program == program).sequence, Is.EqualTo(sequences[program]));
            Assert.That(world.Campaign.Supplies.All(route => route.Blocked), Is.True);
        }

        [Test]
        public static void WaitingOnTheRealSupplyPathStopsSpecialistRefillWhileBasicTrainingContinuesAndThenResumes()
        {
            var world = CreateWorld(); world.Tick(.1, Air);
            var route = world.Campaign.Supplies.First();
            var blockade = route.Path[0];
            Assert.That(world.Campaign.TryDepart(ExpeditionDestination.ForCell(blockade), new[] { Scout }, ExpeditionMode.Travel, out var reason), Is.True, reason);
            Until(world, () => world.Campaign.Phase == ExpeditionPhase.Waiting && world.Campaign.Supplies.All(value => value.Blocked),
                "The actual waiting expedition must block both routes.");
            Tick(world, 6); // Let already dispatched cargo arrive and existing training consume its weapons.
            var elite = Read(world, Elite); var siege = Read(world, Siege); int basic = Read(world, Basic).Personnel;
            int delivered = world.Campaign.Supplies.Sum(value => value.Delivered);
            Tick(world, 4);
            Assert.That(Read(world, Elite).Personnel, Is.EqualTo(elite.Personnel));
            Assert.That(Read(world, Siege).Personnel, Is.EqualTo(siege.Personnel));
            Assert.That(Read(world, Basic).Personnel, Is.GreaterThan(basic));
            Assert.That(world.Campaign.Supplies.Sum(value => value.Delivered), Is.EqualTo(delivered));
            Assert.That(Read(world, Elite).InProgress, Is.Zero); Assert.That(Read(world, Siege).InProgress, Is.Zero);
            Assert.That(world.Campaign.TryWithdraw(out reason), Is.True, reason);
            Until(world, () => world.Campaign.Supplies.Sum(value => value.Delivered) > delivered &&
                Read(world, Elite).Personnel > elite.Personnel && Read(world, Siege).Personnel > siege.Personnel,
                "Removing the real blockade must resume shipment and specialist training.");
        }
    }
}
