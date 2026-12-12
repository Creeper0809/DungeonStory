using System;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    public static class WorldResidentAssetSetup
    {
        [MenuItem("DungeonStory/World/Install Sandbox Character Roles")]
        public static void InstallRoleTrees()
        {
            var routine = Require<ResidentRoutineSO>(WorldContentAssetSetup.Folder + "/Daily resident routine.asset");
            BindRoleTrees(routine);
            BindMealSatisfaction(routine);
        }

        private static void BindMealSatisfaction(ResidentRoutineSO routine)
        {
            using var data = new SerializedObject(routine);
            var binding = data.FindProperty("mealSatisfactionNeed");
            if (binding.objectReferenceValue) return;
            binding.objectReferenceValue = Require<ResidentNeedSO>(WorldContentAssetSetup.Folder + "/Hunger.asset");
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(routine);
        }

        private static void BindRoleTrees(ResidentRoutineSO routine)
        {
            using var data = new SerializedObject(routine);
            Bind("residentTree", "Resident behavior", CharacterActionKind.Duty, CharacterActionKind.Eat, CharacterActionKind.Rest);
            Bind("customerTree", "Customer behavior", CharacterActionKind.Eat, CharacterActionKind.Rest, CharacterActionKind.VisitShop);
            Bind("guardTree", "Guard behavior", CharacterActionKind.Eat, CharacterActionKind.Patrol);
            Bind("invaderTree", "Invader behavior", CharacterActionKind.Eat, CharacterActionKind.RaidObjective);
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(routine);

            void Bind(string field, string label, params CharacterActionKind[] branches)
            {
                var binding = data.FindProperty(field);
                if (binding.objectReferenceValue) return;
                binding.objectReferenceValue = Create<CharacterRoleTreeSO>(label, asset =>
                {
                    var list = asset.FindProperty("branches");
                    list.arraySize = branches.Length;
                    for (int i = 0; i < branches.Length; i++) list.GetArrayElementAtIndex(i).intValue = (int)branches[i];
                });
            }
        }

        internal static void InstallHealthJournal()
        {
            var catalog = Require<ResidentJournalCatalogSO>(WorldContentAssetSetup.Folder + "/Resident journal.asset");
            using var fields = new SerializedObject(catalog);
            var entry = fields.FindProperty("healthHistory");
            if (entry.objectReferenceValue) return;
            entry.objectReferenceValue = JournalEvent("Health history", "journal:health", "{0} · {1}", true);
            fields.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssetIfDirty(catalog);
        }

        // Run after the sandbox performance catalog has been imported.
        public static void InstallPerformanceBindings()
        {
            string folder = WorldContentAssetSetup.Folder + "/";
            InstallPlayGames(Require<ResidentPlaySO>(folder + "Play with a neighbour.asset"),
                Require<WorkProficiencySO>(folder + "Performance/proficiency_social.asset"));
            PerformanceReferenceSO Formula(string name) =>
                Require<CharacterPerformanceSO>(folder + "Performance/" + name + ".asset");

            var routine = Require<ResidentRoutineSO>(folder + "Daily resident routine.asset");
            using var schedule = new SerializedObject(routine);
            var needs = schedule.FindProperty("needs");
            BindNeedProgress(Require<ResidentNeedSO>(folder + "Hunger.asset"), Formula("performance_survival_food-consumption"));
            BindNeedProgress(Require<ResidentNeedSO>(folder + "Sleep.asset"), Formula("performance_survival_fatigue-rate"));
            if (!schedule.FindProperty("negativeMoodDuration").objectReferenceValue) schedule.FindProperty("negativeMoodDuration").objectReferenceValue = Formula("performance_social_negative-mood-duration");
            if (schedule.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(routine);

            var bed = Require<ResidentFacilityUseSO>(folder + "Bed use.asset");
            using var use = new SerializedObject(bed);
            use.FindProperty("usesSleepingPlace").boolValue = true;
            if (!use.FindProperty("reliefPerformance").objectReferenceValue) use.FindProperty("reliefPerformance").objectReferenceValue = Formula("performance_work_rest_sleep-recovery");
            if (use.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(bed);

            void BindNeedProgress(ResidentNeedSO definition, PerformanceReferenceSO formula)
            {
                for (int i = 0; i < needs.arraySize; i++)
                {
                    var entry = needs.GetArrayElementAtIndex(i);
                    if (entry.FindPropertyRelative("definition").objectReferenceValue != definition) continue;
                    if (!entry.FindPropertyRelative("progressionPerformance").objectReferenceValue) entry.FindPropertyRelative("progressionPerformance").objectReferenceValue = formula;
                    return;
                }
                throw new InvalidOperationException("Missing sandbox need profile: " + definition.Id);
            }
        }

        private static void InstallPlayGames(ResidentPlaySO play, WorkProficiencySO social)
        {
            using var data = new SerializedObject(play);
            var games = data.FindProperty("games");
            if (games.arraySize != 0) return;
            games.arraySize = 2;
            var tag = games.GetArrayElementAtIndex(0);
            tag.FindPropertyRelative("rules").objectReferenceValue = Create<ResidentTagPlaySO>("Tag game rules", _ => { });
            var shop = games.GetArrayElementAtIndex(1);
            shop.FindPropertyRelative("rules").objectReferenceValue = Create<ResidentShopPlaySO>("Pretend shop rules", _ => { });
            shop.FindPropertyRelative("beforeAge").doubleValue = 18;
            shop.FindPropertyRelative("proficiency").objectReferenceValue = social;
            shop.FindPropertyRelative("xpPerRound").doubleValue = 1;
            shop.FindPropertyRelative("xpCeiling").doubleValue = 5;
            data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssetIfDirty(play);
        }

        [MenuItem("DungeonStory/World/Install Sandbox Dungeon Kin")]
        public static void InstallDungeonKin()
        {
            WorldPatronageAssetSetup.InstallSandboxPatronage();
            WorldCaptivityAssetSetup.Install();
            var catalog = Require<WorldContentCatalogSO>(WorldContentAssetSetup.Folder + "/WorldCatalog.asset");
            using (var content = new SerializedObject(catalog))
            {
                WorldPassageAssetSetup.Append(content.FindProperty("constructionSkills"),
                    Require<ConstructionSkillSO>(WorldContentAssetSetup.Folder + "/Electrical installation.asset"));
                if (content.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(catalog);
            }
            var journal = Require<ResidentJournalCatalogSO>(WorldContentAssetSetup.Folder + "/Resident journal.asset");
            using var fields = new SerializedObject(journal);
            var binding = fields.FindProperty("admissionHistory");
            if (!binding.objectReferenceValue)
            {
                binding.objectReferenceValue = JournalEvent("Dungeon kin history", "journal:kin-history", "{0} · {1}");
                fields.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssetIfDirty(journal);
            }
        }
        // Explicit balance migration for the already-published sandbox hunger asset.
        public static void UpgradeSandboxNeedConsequences()
        {
            GenerateAndVerify();
            var hunger = Require<ResidentDistressSO>(WorldContentAssetSetup.Folder + "/Prolonged hunger.asset");
            using (var fields = new SerializedObject(hunger))
            {
                var severe = fields.FindProperty("severeAt");
                if (severe.floatValue == .9f)
                {
                    severe.floatValue = .8f;
                    fields.ApplyModifiedPropertiesWithoutUndo();
                    AssetDatabase.SaveAssetIfDirty(hunger);
                }
            }
            WorldBodyAssetSetup.GenerateAndVerify();
        }

        public static void InstallSurvivalCare()
        {
            const string folder = "Assets/Settings/World/SandboxContent/";
            foreach (string name in new[] { "Eat a meal", "Drink water", "Sleep in a bed" })
            {
                var activity = Require<ResidentActivitySO>(folder + name + ".asset");
                using var data = new SerializedObject(activity);
                var survival = data.FindProperty("survivalCare");
                if (survival.boolValue) continue;
                survival.boolValue = true;
                data.FindProperty("survivalPriorityAt").floatValue = .5f;
                if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(activity);
            }
        }

        [MenuItem("DungeonStory/World/Install Resident Routine")]
        public static void GenerateAndVerify() => Install(false);

        public static void UpgradeSandboxNeedComfort() => Install(true);

        private static void Install(bool upgradeExistingComfort)
        {
            string folder = WorldContentAssetSetup.Folder + "/";
            var foodTag = Require<WorldTagSO>(folder + "Food.asset");
            var drinkTag = Create<WorldTagSO>("Drink", so => so.FindProperty("id").stringValue = "#drink");
            var water = Create<WorldItemSO>("Drinking water", so =>
            {
                so.FindProperty("id").stringValue = "drinking-water";
                Append(so.FindProperty("tags"), drinkTag);
            });
            var hunger = Need("Hunger", "need:hunger");
            var thirst = Need("Thirst", "need:thirst");
            var sleep = Need("Sleep", "need:sleep");
            var fun = Need("Fun", "need:fun");
            var excretion = Need("Excretion", "need:excretion");
            var hygiene = Need("Hygiene", "need:hygiene");
            var work = Create<ResidentWorkSO>("Carry out construction", _ => { });
            var eat = Consume("Eat stocked food", foodTag, hunger, true);
            var drink = Consume("Drink stocked water", drinkTag, thirst, false);
            var play = Create<ResidentPlaySO>("Play with a neighbour", so =>
            {
                so.FindProperty("seconds").floatValue = 2.5f;
                so.FindProperty("affinityGain").intValue = 1;
            });
            var social = AssetDatabase.LoadAssetAtPath<WorkProficiencySO>(
                WorldContentAssetSetup.Folder + "/Performance/proficiency_social.asset");
            if (social) InstallPlayGames(play, social);
            using (var data = new SerializedObject(play))
            {
                if (!data.FindProperty("need").objectReferenceValue)
                {
                    data.FindProperty("need").objectReferenceValue = fun;
                    data.FindProperty("relief").floatValue = .08f;
                    data.ApplyModifiedPropertiesWithoutUndo();
                    AssetDatabase.SaveAssetIfDirty(play);
                }
            }
            var duty = Factor("Available work during duty", 0, -2, 1.5f);
            var appetite = Factor("Appetite", 3, 0, 0, hunger);
            var thirstScore = Factor("Desire to drink", 3, 0, 0, thirst);
            var leisure = Factor("Free time", 0, 2, 0);
            var workActivity = Activity("Construction duty", "activity:work", -.5f, work, duty);
            var eatActivity = Activity("Eat a meal", "activity:eat", -.6f, eat, appetite, survivalCare: true);
            var drinkActivity = Activity("Drink water", "activity:drink", -1.2f, drink, thirstScore, survivalCare: true);
            var hungerLevel = Factor("Hunger level", 1, 0, 0, hunger);
            var thirstLevel = Factor("Thirst level", 1, 0, 0, thirst);
            BindUrgency(eatActivity, hungerLevel, .8f);
            BindUrgency(drinkActivity, thirstLevel, .85f);
            const float playBias = -2.2f; // With the free-time bonus of 2, boredom above .20 qualifies.
            var playActivity = Activity("Paired play", "activity:paired-play", playBias, play, leisure);
            var funLevel = Factor("Boredom level", 1, 0, 0, fun);
            using (var data = new SerializedObject(playActivity))
            {
                var factors = data.FindProperty("factors");
                int previousCount = factors.arraySize;
                Append(factors, funLevel);
                var bias = data.FindProperty("baseScore");
                if (factors.arraySize != previousCount && bias.floatValue == -1) bias.floatValue = playBias;
                if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(playActivity);
            }
            var routine = Create<ResidentRoutineSO>("Daily resident routine", so =>
            {
                so.FindProperty("id").stringValue = "resident:daily";
                so.FindProperty("workSeconds").floatValue = 18;
                so.FindProperty("freeSeconds").floatValue = 12;
                var list = so.FindProperty("activities");
                Append(list, workActivity); Append(list, eatActivity); Append(list, playActivity);
            });
            BindRoleTrees(routine);
            BindMealSatisfaction(routine);
            InstallJournal(routine, eat, drink);
            InstallPartnershipEvents(routine);
            InstallTraits(routine, hunger, sleep);

            var prolongedHunger = Create<ResidentDistressSO>("Prolonged hunger", data =>
            {
                data.FindProperty("id").stringValue = "distress:missed-meal";
                data.FindProperty("signal").objectReferenceValue = hungerLevel;
                data.FindProperty("recoveryActivity").objectReferenceValue = eatActivity;
            });
            var prolongedThirst = Create<ResidentDistressSO>("Prolonged thirst", data =>
            {
                data.FindProperty("id").stringValue = "distress:missed-drink";
                data.FindProperty("signal").objectReferenceValue = thirstLevel;
                data.FindProperty("recoveryActivity").objectReferenceValue = drinkActivity;
            });
            using (var data = new SerializedObject(routine))
            {
                var needs = data.FindProperty("needs");
                AddNeed(needs, upgradeExistingComfort, hunger, .04f, .65f, .012f);
                AddNeed(needs, upgradeExistingComfort, thirst, .03f, .85f, .014f);
                Append(data.FindProperty("activities"), drinkActivity);
                Append(data.FindProperty("sustainedNeeds"), prolongedHunger);
                Append(data.FindProperty("sustainedNeeds"), prolongedThirst);
                if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(routine);
            }

            var catalog = Require<WorldContentCatalogSO>(folder + "WorldCatalog.asset");
            var wood = Require<WorldItemSO>(folder + "Wood.asset");
            var stone = Require<WorldItemSO>(folder + "Stone.asset");
            var washSupplies = Create<FacilityInventorySO>("Washbasin supplies", data =>
            {
                data.FindProperty("capacity").intValue = 24;
                data.FindProperty("beltIn").intValue = (int)FacilityPortSides.All;
                Append(data.FindProperty("allowedItems"), water);
            });
            using (var settings = new SerializedObject(catalog))
            using (var schedule = new SerializedObject(routine))
            {
                // The survival balance catalog expresses depletion in points per 180-second day and per working second.
                const float dailyScale = 1f / (100 * 180);
                var needs = schedule.FindProperty("needs");
                AddNeed(needs, upgradeExistingComfort, sleep, .04f, .85f, 0, .0035f);
                AddNeed(needs, upgradeExistingComfort, fun, .04f, .70f, 8 * dailyScale);
                AddNeed(needs, upgradeExistingComfort, excretion, .02f, .85f, 55 * dailyScale, .0005f);
                AddNeed(needs, upgradeExistingComfort, hygiene, .03f, .80f, 54 * dailyScale, .0006f);

                var fatigue = Factor("Fatigue level", 1, 0, 0, sleep);
                var toiletNeed = Factor("Bladder level", 1, 0, 0, excretion);
                var dirt = Factor("Hygiene deficit", 1, 0, 0, hygiene);
                AddFacilityActivity(settings, schedule, "Bed", "bed", "#sleep", wood, sleep, fatigue,
                    "Sleep in a bed", "activity:sleep", 50, .35f, .40f, .70f, survivalCare: true);
                AddFacilityActivity(settings, schedule, "Toilet", "toilet", "#toilet", stone, excretion, toiletNeed,
                    "Use a toilet", "activity:toilet", 3.5f, .75f, .55f, .75f);
                AddFacilityActivity(settings, schedule, "Washbasin", "washbasin", "#wash", stone, hygiene, dirt,
                    "Wash at a basin", "activity:wash", 3.5f, .45f, .60f, .80f, washSupplies, drinkTag);

                var causes = schedule.FindProperty("sustainedNeeds");
                AddMoodBands(causes, fatigue, "sleep", "Tired", "Exhausted", .08f, .15f);
                AddMoodBands(causes, funLevel, "fun", "Bored", "Severely bored", .06f, .12f);
                AddMoodBands(causes, toiletNeed, "excretion", "Needs a toilet", "Urgently needs a toilet", .06f, .12f);
                AddMoodBands(causes, dirt, "hygiene", "Wants to wash", "Filthy", .05f, .10f);
                if (schedule.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(routine);
                if (settings.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(catalog);
            }
            using (var settings = new SerializedObject(catalog))
            {
                WorldInteractionAssetSetup.Install(settings, wood, water);
                Append(settings.FindProperty("tags"), drinkTag);
                Append(settings.FindProperty("items"), water);
                var field = settings.FindProperty("residentRoutine");
                if (field.objectReferenceValue != null && field.objectReferenceValue != routine)
                    throw new InvalidOperationException("The world catalog already uses a different resident routine.");
                if (field.objectReferenceValue == null)
                {
                    field.objectReferenceValue = routine;
                }
                var registered = settings.FindProperty("channels");
                EnvironmentChannelSO toxin = null;
                for (int i = 0; i < registered.arraySize; i++)
                {
                    var entry = registered.GetArrayElementAtIndex(i).objectReferenceValue as EnvironmentChannelSO;
                    if (entry != null && entry.Id == EnvironmentChannels.ToxicGas) { toxin = entry; break; }
                }
                if (toxin == null)
                {
                    toxin = Create<EnvironmentChannelSO>("Toxic gas", so =>
                        so.FindProperty("id").stringValue = EnvironmentChannels.ToxicGas);
                    Append(registered, toxin);
                }
                // Preserve the activity key already present in version 8 resident saves.
                var refuge = Create<ResidentRefugeResponseSO>("Seek refuge", so =>
                    so.FindProperty("id").stringValue = "emergency:gas-evacuation");
                var evacuation = Create<ResidentHighExposureSO>("Evacuate toxic gas", so =>
                {
                    so.FindProperty("channel").objectReferenceValue = toxin;
                    so.FindProperty("dangerAt").floatValue = 10;
                    so.FindProperty("safeAt").floatValue = 3;
                });
                // This existing sandbox rule predates the authored response reference.
                using (var rule = new SerializedObject(evacuation))
                {
                    var action = rule.FindProperty("response");
                    if (action.objectReferenceValue == null)
                    {
                        action.objectReferenceValue = refuge;
                        rule.ApplyModifiedPropertiesWithoutUndo();
                        AssetDatabase.SaveAssetIfDirty(evacuation);
                    }
                }
                using (var schedule = new SerializedObject(routine))
                {
                    var policies = schedule.FindProperty("hazards");
                    if (policies.arraySize == 0) Append(policies, evacuation);
                    if (schedule.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(routine);
                }
                if (settings.ApplyModifiedPropertiesWithoutUndo())
                    AssetDatabase.SaveAssetIfDirty(catalog);
            }
            var world = Require<GridDefinitionSO>(WorldContentAssetSetup.GridAsset).CreateWorld();
            if (!world.Facilities.MatchesItem("drinking-water", "#drink"))
                throw new InvalidOperationException("The sandbox catalog must register drinking water with its drink tag.");
            const string resident = "routine-setup-check";
            if (!world.Construction.Workforce.TryAdd(resident, new CellCoord(0, 0), 4) ||
                !world.Residents.TryEnroll(resident) || !world.Residents.TryRead(resident, out _) ||
                !world.Residents.TryReadNeed(resident, "need:hunger", out _) || !world.Residents.TryReadNeed(resident, "need:thirst", out _) ||
                !world.Residents.TryReadNeed(resident, sleep.Id, out _) || !world.Residents.TryReadNeed(resident, fun.Id, out _) ||
                !world.Residents.TryReadNeed(resident, excretion.Id, out _) || !world.Residents.TryReadNeed(resident, hygiene.Id, out _) ||
                !world.Residents.TryUnenroll(resident))
                throw new InvalidOperationException("Cannot enroll a resident, read authored needs, or release the resident in the sandbox world.");
            Debug.Log("Resident activities, score factors and daily schedule are registered on the sandbox catalog.");
        }

        private static void InstallPartnershipEvents(ResidentRoutineSO routine)
        {
            using var schedule = new SerializedObject(routine);
            if (!schedule.FindProperty("sharedRestEvent").objectReferenceValue)
                schedule.FindProperty("sharedRestEvent").objectReferenceValue = JournalEvent("Shared bedroom rest", "journal:shared-rest", "{0} · {1}와 함께 자고 개운하게 일어났다.");
            Bind("datingEvent", "Dating started", "journal:dating", "{0} · 연애 시작 (연인 {1})");
            Bind("marriageEvent", "Residents married", "journal:marriage", "{0} · 결혼 (배우자 {1})");
            Bind("householdEvent", "Household formed", "journal:household", "{0} · 새 가구를 꾸렸다 (배우자 {1})");
            Bind("romanticIncidentEvent", "Romantic incident", "journal:romantic-incident", "{0} · 연애 사건 · {1}");
            if (schedule.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(routine);

            void Bind(string field, string label, string id, string format)
            {
                var binding = schedule.FindProperty(field);
                if (!binding.objectReferenceValue)
                    binding.objectReferenceValue = JournalEvent(label, id, format, true);
            }
        }

        private static void InstallJournal(ResidentRoutineSO routine, ResidentMealSO eatAction, ResidentMealSO drinkAction)
        {
            using var schedule = new SerializedObject(routine);
            var journal = schedule.FindProperty("journal");
            var checkout = JournalEvent("Checkout completed", "journal:checkout", "{0} · {1}에게 상품을 팔고 {2}골드를 받았다.");
            var replenishment = JournalEvent("Stock replenished", "journal:replenishment", "{0} · 보충 납품 {2}개 ({1})");
            var expedition = JournalEvent("Expedition history", "journal:expedition", "{0} · 원정 · {1}", true);
            var traitChange = JournalEvent("Trait changed", "journal:trait-change", "{0} · {1}");
            var recruited = JournalEvent("Resident recruited", "journal:recruited", "{0} · 정착지에 합류했다.");
            if (journal.objectReferenceValue is ResidentJournalCatalogSO existing)
            {
                // Preserve custom references when moving the original catalog bindings to their producing actions.
                using var fields = new SerializedObject(existing);
                Migrate("meal", eatAction);
                Migrate("drink", drinkAction);
                if (!fields.FindProperty("checkoutCompleted").objectReferenceValue)
                    fields.FindProperty("checkoutCompleted").objectReferenceValue = checkout;
                if (!fields.FindProperty("replenishmentCompleted").objectReferenceValue)
                    fields.FindProperty("replenishmentCompleted").objectReferenceValue = replenishment;
                if (!fields.FindProperty("expedition").objectReferenceValue)
                    fields.FindProperty("expedition").objectReferenceValue = expedition;
                if (!fields.FindProperty("traitChanged").objectReferenceValue)
                    fields.FindProperty("traitChanged").objectReferenceValue = traitChange;
                if (!fields.FindProperty("recruited").objectReferenceValue)
                    fields.FindProperty("recruited").objectReferenceValue = recruited;
                if (fields.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(existing);
                return;

                void Migrate(string field, ResidentMealSO action)
                {
                    var previous = fields.FindProperty(field);
                    var assigned = previous.objectReferenceValue as ResidentJournalEventSO;
                    if (!assigned) return;
                    BindConsumptionEvent(action, assigned);
                    Append(fields.FindProperty("registeredEvents"), assigned);
                    previous.objectReferenceValue = null;
                }
            }
            var meal = JournalEvent("Meal completed", "journal:meal", "{0} · 식사를 마쳤다.");
            var drink = JournalEvent("Drink completed", "journal:drink", "{0} · 물을 마셨다.");
            BindConsumptionEvent(eatAction, meal);
            BindConsumptionEvent(drinkAction, drink);
            var play = JournalEvent("Paired play completed", "journal:paired-play", "{0} · 함께 논 주민은 {1}.");
            var facilityUse = JournalEvent("Facility use completed", "journal:facility-use", "{0} · {1} 이용을 마쳤다.");
            var onset = JournalEvent("Distress started", "journal:distress-started", "{0} · {1} 때문에 평정을 잃었다.", true);
            var recovery = JournalEvent("Distress recovered", "journal:distress-recovered", "{0} · 평정을 되찾았다.", true);
            var plunder = JournalEvent("Stock taken", "journal:plunder", "{0} · {1}에서 물자 {2}개를 가져갔다.", true);
            var local = Create<ResidentWitnessRuleSO>("Participants and visible neighbours", data =>
            {
                data.FindProperty("includeLocalWitnesses").boolValue = true;
                data.FindProperty("witnessRadius").intValue = 4;
            });
            var participants = Create<ResidentWitnessRuleSO>("Participants only", data =>
            {
                data.FindProperty("includeLocalWitnesses").boolValue = false;
                data.FindProperty("witnessRadius").intValue = 0;
            });
            var relay = Create<ResidentRelayRuleSO>("Word of mouth", data =>
            {
                data.FindProperty("lifetimeSeconds").floatValue = 180;
                data.FindProperty("maxHops").intValue = 3;
                data.FindProperty("selectionWeight").intValue = 1;
            });
            var sighting = Topic("Goods carried from store", "rumor:store-plunder", plunder, local, relay,
                "{0}, {1}에서 짐을 들고 나옴", "😅");
            var privateNews = Topic("A resident in distress", "rumor:distress", onset, participants, relay,
                "{0}, {1} 때문에 평정을 잃음", "☹");
            journal.objectReferenceValue = Create<ResidentJournalCatalogSO>("Resident journal", data =>
            {
                var registered = data.FindProperty("registeredEvents");
                Append(registered, meal);
                Append(registered, drink);
                data.FindProperty("pairedPlay").objectReferenceValue = play;
                data.FindProperty("facilityUse").objectReferenceValue = facilityUse;
                data.FindProperty("distressStarted").objectReferenceValue = onset;
                data.FindProperty("distressRecovered").objectReferenceValue = recovery;
                data.FindProperty("plunder").objectReferenceValue = plunder;
                data.FindProperty("checkoutCompleted").objectReferenceValue = checkout;
                data.FindProperty("replenishmentCompleted").objectReferenceValue = replenishment;
                data.FindProperty("expedition").objectReferenceValue = expedition;
                data.FindProperty("traitChanged").objectReferenceValue = traitChange;
                data.FindProperty("recruited").objectReferenceValue = recruited;
                var topics = data.FindProperty("topics");
                Append(topics, sighting);
                Append(topics, privateNews);
            });
            schedule.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssetIfDirty(routine);
        }

        public static void UpgradeSandboxTraits()
        {
            string folder = WorldContentAssetSetup.Folder + "/";
            InstallTraits(Require<ResidentRoutineSO>(folder + "Daily resident routine.asset"),
                Require<ResidentNeedSO>(folder + "Hunger.asset"), Require<ResidentNeedSO>(folder + "Sleep.asset"));
            WorldDefenseAssetSetup.InstallSandboxPlunderTask();
        }

        internal static ResidentTaskSO EnsurePlunderTask() => CreateTask("Plunder task", ResidentTasks.Plunder, "약탈 작업 속도");

        private static ResidentTaskSO CreateTask(string name, string id, string label) =>
            Create<ResidentTaskSO>(name, fields =>
            {
                fields.FindProperty("id").stringValue = id;
                fields.FindProperty("label").stringValue = label;
            });

        private static void InstallTraits(ResidentRoutineSO routine, ResidentNeedSO hunger, ResidentNeedSO sleep)
        {
            var appetite = Trait("Small appetite", "trait:small-appetite", "소식가",
                Scale<ResidentNeedProgressTraitSO>("Slower hunger", hunger, .75),
                Scale<ResidentNeedReliefTraitSO>("More filling meals", hunger, 1.1));
            var lightSleep = Trait("Light sleeper", "trait:light-sleeper", "얕은 잠",
                Scale<ResidentNeedProgressTraitSO>("Faster fatigue", sleep, 1.2),
                Scale<ResidentNeedReliefTraitSO>("Less restful sleep", sleep, .9));
            var hostile = Allegiance("Hostile allegiance", CharacterAllegiance.Hostile);
            var ally = Allegiance("Allied allegiance", CharacterAllegiance.Ally);
            var plunderTask = EnsurePlunderTask();
            var resupplyTask = CreateTask("Resupply task", ResidentTasks.Resupply, "시설 보충 보행 속도");
            // Unity imports the former enum into legacyTask. Transfer only populated legacy references.
            foreach (string guid in AssetDatabase.FindAssets("t:ResidentTaskScaleSO", new[] { "Assets" }))
            {
                var effect = AssetDatabase.LoadAssetAtPath<ResidentTaskScaleSO>(AssetDatabase.GUIDToAssetPath(guid));
                using var data = new SerializedObject(effect);
                var previous = data.FindProperty("legacyTask");
                if (previous.intValue is not (1 or 2)) continue;
                var reference = data.FindProperty("taskDefinition");
                if (!reference.objectReferenceValue) reference.objectReferenceValue = previous.intValue == 1 ? plunderTask : resupplyTask;
                previous.intValue = 0;
                data.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssetIfDirty(effect);
            }
            var plunder = TaskScale("Faster plunder", plunderTask, 1.5);
            var resupply = TaskScale("Faster resupply", resupplyTask, 1.25);
            var quartermaster = Create<ResidentTraitSO>("Quartermaster", fields =>
            {
                fields.FindProperty("id").stringValue = "trait:quartermaster";
                fields.FindProperty("label").stringValue = "보급 경험";
                var groups = fields.FindProperty("conditionalEffects");
                groups.arraySize = 2;
                BindGroup(groups.GetArrayElementAtIndex(0), hostile, plunder);
                BindGroup(groups.GetArrayElementAtIndex(1), ally, resupply);
            });
            RemoveLegacyText(appetite, "배고픔이 25% 느리게 쌓이고, 한 끼로 허기가 10% 더 줄어듭니다.");
            RemoveLegacyText(lightSleep, "피로가 20% 빠르게 쌓이고, 같은 시간 자도 피로가 10% 덜 풀립니다.");
            RemoveLegacyText(quartermaster, "적대 세력일 때는 약탈 작업 효율이 50% 오릅니다. 아군일 때는 시설에 물자를 보충하러 걷는 속도가 25% 빨라집니다.");
            using var schedule = new SerializedObject(routine);
            var traits = schedule.FindProperty("traits");
            Append(traits, appetite);
            Append(traits, lightSleep);
            Append(traits, quartermaster);
            var sameSex = Trait("Same-sex romance", "trait:same-sex-romance", "동성애자", Preference("Same-sex partners", 2));
            var bisexual = Trait("Bisexual romance", "trait:bisexual-romance", "양성애자", Preference("Partners of either sex", 3));
            Append(traits, sameSex);
            Append(traits, bisexual);
            var rake = Trait("Rake", "trait:rake", "난봉꾼", Create<ResidentRakeEffectSO>("Uncommitted flirting", _ => { }));
            Append(traits, rake);
            var startingGroups = schedule.FindProperty("startingTraitGroups");
            InstallStartingTraitGroup(startingGroups, 90, sameSex, bisexual);
            InstallStartingTraitGroup(startingGroups, 95, rake);
            if (schedule.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(routine);

            static ResidentRomanticPreferenceSO Preference(string name, int partners) =>
                Create<ResidentRomanticPreferenceSO>(name, fields => fields.FindProperty("partners").intValue = partners);

            static TraitAllegianceConditionSO Allegiance(string name, CharacterAllegiance allegiance) =>
                Create<TraitAllegianceConditionSO>(name, fields => fields.FindProperty("allegiance").intValue = (int)allegiance);
            static ResidentTaskScaleSO TaskScale(string name, ResidentTaskSO task, double factor)
            {
                return Create<ResidentTaskScaleSO>(name, fields =>
                {
                    fields.FindProperty("taskDefinition").objectReferenceValue = task;
                    fields.FindProperty("factor").doubleValue = factor;
                });
            }

            static void RemoveLegacyText(ResidentTraitSO trait, string previous)
            {
                using var data = new SerializedObject(trait);
                var text = data.FindProperty("description");
                if (text.stringValue != previous) return;
                text.stringValue = string.Empty;
                data.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.SaveAssetIfDirty(trait);
            }
            static void BindGroup(SerializedProperty group, ResidentTraitConditionSO condition, ResidentTraitEffectSO effect)
            {
                group.FindPropertyRelative("condition").objectReferenceValue = condition;
                Append(group.FindPropertyRelative("effects"), effect);
            }

            static T Scale<T>(string name, ResidentNeedSO need, double factor) where T : ResidentNeedScaleSO =>
                Create<T>(name, fields =>
                {
                    fields.FindProperty("need").objectReferenceValue = need;
                    fields.FindProperty("factor").doubleValue = factor;
                });

            static ResidentTraitSO Trait(string name, string id, string label, params ResidentTraitEffectSO[] effects) =>
                Create<ResidentTraitSO>(name, fields =>
                {
                    fields.FindProperty("id").stringValue = id;
                    fields.FindProperty("label").stringValue = label;
                    foreach (var effect in effects) Append(fields.FindProperty("effects"), effect);
                });
        }

        private static void InstallStartingTraitGroup(SerializedProperty groups, int noTraitWeight, params ResidentTraitSO[] traits)
        {
            for (int i = 0; i < groups.arraySize; i++)
            {
                var options = groups.GetArrayElementAtIndex(i).FindPropertyRelative("options");
                for (int j = 0; j < options.arraySize; j++)
                {
                    var trait = options.GetArrayElementAtIndex(j).FindPropertyRelative("trait").objectReferenceValue as ResidentTraitSO;
                    if (Array.IndexOf(traits, trait) >= 0) return;
                }
            }
            int index = groups.arraySize++;
            var group = groups.GetArrayElementAtIndex(index);
            group.FindPropertyRelative("noTraitWeight").intValue = noTraitWeight;
            var entries = group.FindPropertyRelative("options");
            entries.arraySize = traits.Length;
            for (int i = 0; i < traits.Length; i++)
            {
                var entry = entries.GetArrayElementAtIndex(i);
                entry.FindPropertyRelative("trait").objectReferenceValue = traits[i];
                entry.FindPropertyRelative("weight").intValue = 5;
            }
        }

        private static void BindConsumptionEvent(ResidentMealSO action, ResidentJournalEventSO definition)
        {
            using var data = new SerializedObject(action);
            var completion = data.FindProperty("completedEvent");
            if (completion.objectReferenceValue) return;
            completion.objectReferenceValue = definition;
            data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssetIfDirty(action);
        }

        internal static ResidentJournalEventSO JournalEvent(string label, string id, string format, bool important = false)
        {
            var text = JournalText(label + " journal text", format);
            return Create<ResidentJournalEventSO>(label, data =>
            {
                data.FindProperty("id").stringValue = id;
                data.FindProperty("important").boolValue = important;
                data.FindProperty("journalText").objectReferenceValue = text;
            });
        }

        private static ResidentRumorTopicSO Topic(string label, string id, ResidentJournalEventSO source,
            ResidentWitnessRuleSO witnesses, ResidentRelayRuleSO relay, string format, string emoticon)
        {
            var text = JournalText(label + " claim text", format);
            return Create<ResidentRumorTopicSO>(label, data =>
            {
                data.FindProperty("id").stringValue = id;
                data.FindProperty("source").objectReferenceValue = source;
                data.FindProperty("witnesses").objectReferenceValue = witnesses;
                data.FindProperty("relay").objectReferenceValue = relay;
                data.FindProperty("claimText").objectReferenceValue = text;
                data.FindProperty("emoticon").stringValue = emoticon;
            });
        }

        private static ResidentJournalTextSO JournalText(string label, string format) =>
            Create<ResidentJournalTextSO>(label, data => data.FindProperty("format").stringValue = format);

        private static ResidentNeedSO Need(string name, string id) =>
            Create<ResidentNeedSO>(name, data => data.FindProperty("id").stringValue = id);

        private static void AddFacilityActivity(SerializedObject catalog, SerializedObject routine,
            string facilityName, string facilityId, string tagId, WorldItemSO material, ResidentNeedSO need,
            ResidentScoreFactorSO signal, string activityName, string activityId, float seconds, float relief,
            float routineAt, float urgentAt, FacilityInventorySO inventory = null, WorldTagSO supplyTag = null, bool survivalCare = false)
        {
            var tag = Create<WorldTagSO>(facilityName + " service", data => data.FindProperty("id").stringValue = tagId);
            var seats = Create<FacilitySeatsSO>(facilityName + " capacity", data =>
            {
                data.FindProperty("count").intValue = 1;
                data.FindProperty("serviceTag").objectReferenceValue = tag;
            });
            var blueprint = Create<FacilityBlueprintSO>(facilityName, data =>
            {
                data.FindProperty("id").stringValue = facilityId;
                WorldContentAssetSetup.Amounts(data, "materials", (material, 2));
                Append(data.FindProperty("features"), seats);
                if (inventory) Append(data.FindProperty("features"), inventory);
            });
            Append(catalog.FindProperty("tags"), tag);
            Append(catalog.FindProperty("facilities"), blueprint);
            var use = Create<ResidentFacilityUseSO>(facilityName + " use", data =>
            {
                data.FindProperty("facilityTag").objectReferenceValue = tag;
                data.FindProperty("supplyTag").objectReferenceValue = supplyTag;
                data.FindProperty("need").objectReferenceValue = need;
                data.FindProperty("seconds").floatValue = seconds;
                data.FindProperty("relief").floatValue = relief;
            });
            var activity = Activity(activityName, activityId, -routineAt, use, signal, survivalCare);
            BindUrgency(activity, signal, urgentAt);
            Append(routine.FindProperty("activities"), activity);
        }

        private static void AddMoodBands(SerializedProperty causes, ResidentConsiderationSO signal, string key,
            string lowLabel, string criticalLabel, float lowLoss, float criticalLoss)
        {
            // Both sustained effects may coexist. Their sum at the critical band equals the authored critical penalty.
            AddBand(lowLabel, "low", .65f, lowLoss);
            AddBand(criticalLabel, "critical", .85f, criticalLoss - lowLoss);

            void AddBand(string label, string band, float threshold, float loss)
            {
                var cause = Create<ResidentDistressSO>(label, data =>
                {
                    data.FindProperty("id").stringValue = "distress:" + key + "-" + band;
                    data.FindProperty("signal").objectReferenceValue = signal;
                    data.FindProperty("unmetAt").floatValue = threshold;
                    data.FindProperty("severeAt").floatValue = threshold;
                    data.FindProperty("moodLoss").floatValue = loss;
                    data.FindProperty("stackLimit").intValue = 1;
                });
                Append(causes, cause);
            }
        }

        private static void AddNeed(SerializedProperty needs, bool upgradeExistingComfort, ResidentNeedSO definition, float comfortMood, float initialSatisfaction, float perSecond,
            float workPerSecond = 0)
        {
            for (int i = 0; i < needs.arraySize; i++)
            {
                var existing = needs.GetArrayElementAtIndex(i);
                if (existing.FindPropertyRelative("definition").objectReferenceValue != definition) continue;
                if (upgradeExistingComfort && existing.FindPropertyRelative("comfortAtOrAbove").floatValue == 1 &&
                    existing.FindPropertyRelative("comfortMood").floatValue == 0)
                    ConfigureComfort(existing);
                return;
            }
            int index = needs.arraySize++;
            var entry = needs.GetArrayElementAtIndex(index);
            entry.FindPropertyRelative("definition").objectReferenceValue = definition;
            entry.FindPropertyRelative("progressionPerformance").objectReferenceValue = null;
            entry.FindPropertyRelative("minimum").floatValue = 0;
            entry.FindPropertyRelative("maximum").floatValue = 1;
            entry.FindPropertyRelative("initialSatisfaction").floatValue = initialSatisfaction;
            entry.FindPropertyRelative("perSecond").floatValue = perSecond;
            entry.FindPropertyRelative("workPerSecond").floatValue = workPerSecond;
            entry.FindPropertyRelative("satisfactionValues").boolValue = true;
            ConfigureComfort(entry);

            void ConfigureComfort(SerializedProperty profile)
            {
                profile.FindPropertyRelative("comfortAtOrAbove").floatValue = .85f;
                profile.FindPropertyRelative("comfortMood").floatValue = comfortMood;
            }
        }

        private static ResidentMealSO Consume(string name, WorldTagSO itemTag, ResidentNeedSO need, bool countsAsMeal)
        {
            var action = Create<ResidentMealSO>(name, so =>
            {
                so.FindProperty("foodTag").objectReferenceValue = itemTag;
                so.FindProperty("relief").floatValue = .65f;
                so.FindProperty("countsAsMeal").boolValue = countsAsMeal;
                so.FindProperty("providesNutrition").boolValue = countsAsMeal;
            });
            BindNeed(action, need);
            return action;
        }

        private static ResidentScoreFactorSO Factor(string name, float weight, float freeTime, float work, ResidentNeedSO need = null)
        {
            var factor = Create<ResidentScoreFactorSO>(name, so =>
            {
                so.FindProperty("needWeight").floatValue = weight;
                so.FindProperty("freeTime").floatValue = freeTime;
                so.FindProperty("availableWork").floatValue = work;
            });
            if (need != null) BindNeed(factor, need);
            return factor;
        }

        private static void BindNeed(ScriptableObject asset, ResidentNeedSO need)
        {
            using var data = new SerializedObject(asset);
            var field = data.FindProperty("need");
            if (field.objectReferenceValue != null) return;
            field.objectReferenceValue = need;
            data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssetIfDirty(asset);
        }

        private static void BindUrgency(ResidentActivitySO activity, ResidentConsiderationSO signal, float threshold)
        {
            using var data = new SerializedObject(activity);
            var field = data.FindProperty("urgentSignal");
            if (field.objectReferenceValue != null) return;
            field.objectReferenceValue = signal;
            data.FindProperty("urgentAt").floatValue = threshold;
            data.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssetIfDirty(activity);
        }

        private static ResidentActivitySO Activity(string name, string id, float bias, ResidentExecutorSO action, ResidentScoreFactorSO factor, bool survivalCare = false) =>
            Create<ResidentActivitySO>(name, so =>
            {
                so.FindProperty("id").stringValue = id;
                so.FindProperty("action").objectReferenceValue = action;
                so.FindProperty("baseScore").floatValue = bias;
                so.FindProperty("survivalCare").boolValue = survivalCare;
                Append(so.FindProperty("factors"), factor);
            });
    }
}
