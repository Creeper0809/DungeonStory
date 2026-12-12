using System;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static class HealthExpansionAuthoring
    {
        private const string Root = "Assets/Settings/World/HealthExpansion";
        private const string Sandbox = "Assets/Settings/World/SandboxContent/";

        [MenuItem("DungeonStory/World/Install Health Expansion")]
        public static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Health authoring requires an idle Editor outside Play mode.");
            if (!AssetDatabase.IsValidFolder(Root)) AssetDatabase.CreateFolder("Assets/Settings/World", "HealthExpansion");
            var walking = Require<BodyCapacitySO>(Sandbox + "Walking.asset");
            var mental = Require<BodyCapacitySO>(Sandbox + "Mental maintenance.asset");
            var breathing = Require<BodyCapacitySO>(Sandbox + "Respiratory exchange.asset");
            var dressing = Require<WorldItemSO>(Sandbox + "Wound dressing.asset");
            var water = Require<WorldItemSO>(Sandbox + "Drinking water.asset");
            var drugItem = Item("Immunosuppressant", "item:immunosuppressant", "면역억제제");
            var stimulantItem = Item("Stimulant", "item:stimulant", "각성제");
            var vaccineItem = Item("Contact fever vaccine", "item:contact-fever-vaccine", "접촉열 백신");
            var detoxItem = Item("Stimulant antidote", "item:stimulant-antidote", "각성제 해독약");
            var recoveryItem = Item("Withdrawal care medicine", "item:withdrawal-care", "금단 치료약");
            var substance = Asset<BodySubstanceSO>("Immunosuppressive substance", s =>
            {
                Text(s, "id", "substance:immunosuppressant"); Text(s, "label", "면역억제 성분");
                Number(s, "clearancePerSecond", .002); Number(s, "effectiveDose", 1); Number(s, "toxicDose", 4);
                Number(s, "immuneResponseFactor", .25);
            });
            var medication = Asset<BodyMedicationSO>("Immunosuppressive medication", s =>
            {
                Text(s, "id", "medication:immunosuppressant"); Text(s, "label", "면역억제제"); Ref(s, "item", drugItem);
                s.FindProperty("oral").boolValue = true;
                var doses = s.FindProperty("ingredients"); doses.arraySize = 1;
                doses.GetArrayElementAtIndex(0).FindPropertyRelative("substance").objectReferenceValue = substance;
                doses.GetArrayElementAtIndex(0).FindPropertyRelative("amount").doubleValue = 1;
            });
            var stimulant = Asset<BodySubstanceSO>("Stimulant substance", s =>
            {
                Text(s, "id", "substance:stimulant"); Text(s, "label", "각성 성분");
                Number(s, "clearancePerSecond", .02); Number(s, "effectiveDose", 1); Number(s, "toxicDose", 4);
                Number(s, "toleranceGainPerSecond", .004); Number(s, "toleranceRecoveryPerSecond", .001);
                Number(s, "dependenceGainPerSecond", .003); Number(s, "dependenceRecoveryPerSecond", .0005);
                CapacityFactor(s, "active", walking, 1.25);
                CapacityFactor(s, "withdrawal", walking, .7);
                CapacityFactor(s, "toxicity", mental, .5);
            });
            var stimulantMedication = Asset<BodyMedicationSO>("Stimulant medication", s =>
            {
                Text(s, "id", "medication:stimulant"); Text(s, "label", "각성제"); Ref(s, "item", stimulantItem);
                s.FindProperty("oral").boolValue = true;
                var doses = s.FindProperty("ingredients"); doses.arraySize = 1;
                doses.GetArrayElementAtIndex(0).FindPropertyRelative("substance").objectReferenceValue = stimulant;
                doses.GetArrayElementAtIndex(0).FindPropertyRelative("amount").doubleValue = 1;
            });
            var contactTrigger = Asset<ContactIllnessTriggerSO>("Contact fever exposure", s =>
            { Number(s, "incubationSeconds", 60); Number(s, "recoveryWork", 600); });
            var fever = Illness("Contact fever", "illness:contact-fever", "접촉열", walking, contactTrigger, .9f);
            var pathogen = Asset<BodyPathogenSO>("Contact fever pathogen", s =>
            {
                Ref(s, "illness", fever); Number(s, "infectiousDose", 1); Number(s, "doseClearancePerSecond", .001);
                Number(s, "emissionPerSecond", .025); Number(s, "radiusCells", 2);
                Number(s, "recoveredImmunity", .8); Number(s, "memoryDecayPerSecond", .00001);
            });
            var vaccine = Asset<BodyVaccineSO>("Contact fever immunization", s =>
            {
                Text(s, "id", "vaccine:contact-fever"); Text(s, "label", "접촉열 백신"); Ref(s, "pathogen", pathogen);
                Number(s, "formationSeconds", 120); Number(s, "protection", .9);
            });
            var clinical = Asset<ClinicalConditionTriggerSO>("Pregnancy clinical condition", s => Number(s, "recoveryWork", 600));
            var complicationIllness = Illness("Pregnancy complication condition", "illness:pregnancy-complication", "임신 합병증", walking, clinical, .8f);
            var hypoxia = Asset<BodyPregnancyCapacityStressSO>("Pregnancy respiratory stress", s =>
            { Ref(s, "capacity", breathing); Number(s, "below", .7); });
            var infection = Asset<BodyPregnancyIllnessStressSO>("Pregnancy contact infection stress", s =>
            { Ref(s, "illness", fever); Number(s, "severity", .6); });
            var complication = Asset<BodyPregnancyComplicationSO>("Pregnancy respiratory and infection complication", s =>
            {
                Text(s, "id", "pregnancy-risk:respiratory-infection"); Text(s, "label", "호흡·감염 합병증"); Ref(s, "illness", complicationIllness);
                Append(s.FindProperty("stresses"), hypoxia); Append(s.FindProperty("stresses"), infection);
                Number(s, "fromProgress", .1); Number(s, "accumulationPerSecond", .002); Number(s, "recoveryPerSecond", .001);
                Number(s, "onset", .5); Number(s, "fetalLossPerSecond", .0001); Number(s, "bloodLossPerSecond", .0001);
                Number(s, "emergencyThreshold", .9); Number(s, "viableProgress", .8);
            });
            var drugEffect = Asset<MedicationEffectSO>("Administer immunosuppressant", s => Ref(s, "medication", medication));
            var stimulantEffect = Asset<MedicationEffectSO>("Administer stimulant", s => Ref(s, "medication", stimulantMedication));
            var vaccineEffect = Asset<VaccinationEffectSO>("Administer contact fever vaccine", s =>
            { Ref(s, "vaccine", vaccine); Ref(s, "medicalSupply", vaccineItem); });
            var stabilize = Asset<PregnancyStabilizationEffectSO>("Stabilize pregnancy", s =>
            { Ref(s, "medicalSupply", dressing); Number(s, "relief", .5); });
            var drugOperation = Operation("Immunosuppressive treatment", "treatment:immunosuppressant", "면역억제제 투여", drugEffect);
            var stimulantOperation = Operation("Stimulant treatment", "treatment:stimulant", "각성제 투여", stimulantEffect);
            var vaccineOperation = Operation("Contact fever vaccination", "treatment:contact-fever-vaccine", "접촉열 예방접종", vaccineEffect);
            var stabilizeOperation = Operation("Pregnancy stabilization", "treatment:pregnancy-stabilization", "임신 안정 처치", stabilize);
            var detox = Asset<SubstanceCareEffectSO>("Reduce stimulant burden", s =>
            { Ref(s, "substance", stimulant); Ref(s, "medicalSupply", detoxItem); Number(s, "amountReduction", 1); });
            var dependencyCare = Asset<SubstanceCareEffectSO>("Treat stimulant dependence", s =>
            { Ref(s, "substance", stimulant); Ref(s, "medicalSupply", recoveryItem); Number(s, "dependenceReduction", .25); });
            var detoxOperation = Operation("Stimulant detoxification", "treatment:stimulant-detoxification", "각성제 해독", detox);
            var recoveryOperation = Operation("Stimulant withdrawal care", "treatment:stimulant-withdrawal", "각성제 금단 치료", dependencyCare);
            var drugRecipe = Recipe("Prepare immunosuppressant", "health:immunosuppressant", drugItem, dressing, water);
            var stimulantRecipe = Recipe("Prepare stimulant", "health:stimulant", stimulantItem, dressing, water);
            var vaccineRecipe = Recipe("Prepare contact fever vaccine", "health:contact-fever-vaccine", vaccineItem, dressing, water);
            var detoxRecipe = Recipe("Prepare stimulant antidote", "health:stimulant-antidote", detoxItem, dressing, water);
            var recoveryRecipe = Recipe("Prepare withdrawal care", "health:withdrawal-care", recoveryItem, dressing, water);
            foreach (string path in new[] { Sandbox + "WorldCatalog.asset", "Assets/Settings/World/Demo/DemoCatalog.asset" })
            {
                var catalog = Require<WorldContentCatalogSO>(path);
                Edit(catalog, s =>
                {
                    foreach (var item in new[] { drugItem, stimulantItem, vaccineItem, detoxItem, recoveryItem, dressing, water }) Append(s.FindProperty("items"), item);
                    foreach (var surgery in new[] { drugOperation, stimulantOperation, vaccineOperation, stabilizeOperation, detoxOperation, recoveryOperation }) Append(s.FindProperty("surgeries"), surgery);
                    var bodies = s.FindProperty("bodyPlans");
                    for (int i = 0; i < bodies.arraySize; i++)
                    {
                        var body = bodies.GetArrayElementAtIndex(i).objectReferenceValue as BodyPlanSO;
                        if (!body) throw new InvalidOperationException("Missing body in " + path);
                        ConfigureBody(body, new[] { substance, stimulant }, new[] { medication, stimulantMedication }, pathogen, vaccine, fever, complication, complicationIllness);
                    }
                    ConfigureBench(s, new[] { drugRecipe, stimulantRecipe, vaccineRecipe, detoxRecipe, recoveryRecipe }, drugItem, stimulantItem, vaccineItem, detoxItem, recoveryItem, dressing, water);
                });
            }
            var storage = Require<FacilityInventorySO>("Assets/Settings/World/Demo/DemoStorageInventory.asset");
            Edit(storage, s => ExtendAllowed(s, drugItem, stimulantItem, vaccineItem, detoxItem, recoveryItem));
            var scenario = Require<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset");
            Edit(scenario, s =>
            {
                var facilities = s.FindProperty("facilities");
                for (int i = 0; i < facilities.arraySize; i++)
                {
                    var facility = facilities.GetArrayElementAtIndex(i);
                    if (facility.FindPropertyRelative("id").stringValue != "demo-supplies") continue;
                    AddInitialStock(facility.FindPropertyRelative("stock"), drugItem, 4);
                    AddInitialStock(facility.FindPropertyRelative("stock"), vaccineItem, 4);
                    AddInitialStock(facility.FindPropertyRelative("stock"), stimulantItem, 4);
                    return;
                }
                throw new InvalidOperationException("Demo supplies are missing.");
            });
            ConfigureOrganContent(dressing, breathing);
            ConfigureMedicationRoutine(stimulantMedication, stimulant, stimulantItem);
            AssetDatabase.SaveAssets();
        }

        private static void ConfigureMedicationRoutine(BodyMedicationSO medication, BodySubstanceSO substance, WorldItemSO item)
        {
            var itemTag = Asset<WorldTagSO>("Oral medicine tag", s => Text(s, "id", "#oral-medicine"));
            var serviceTag = Asset<WorldTagSO>("Medicine collection tag", s => Text(s, "id", "#medicine-collection"));
            Edit(item, s => Append(s.FindProperty("tags"), itemTag));
            var condition = Asset<MedicationWithdrawalConditionSO>("Stimulant withdrawal condition", s =>
            { Ref(s, "substance", substance); Number(s, "atLeast", .2); });
            var policy = Asset<BodyMedicationPolicySO>("Stimulant withdrawal medication policy", s =>
            {
                Ref(s, "medication", medication); Number(s, "minimumIntervalSeconds", 60); Number(s, "maximumBodyBurden", .5);
                Append(s.FindProperty("conditions"), condition);
            });
            var action = Asset<ResidentMedicationSO>("Take withdrawal medication", s =>
            { Ref(s, "policy", policy); Ref(s, "itemTag", itemTag); Ref(s, "serviceTag", serviceTag); });
            var activity = Asset<ResidentActivitySO>("Withdrawal self care", s =>
            { Text(s, "id", "activity:withdrawal-medication"); Ref(s, "action", action); s.FindProperty("baseScore").floatValue = 1; });
            var dispenser = Asset<FacilitySeatsSO>("Medicine collection position", s =>
            { s.FindProperty("count").intValue = 1; Ref(s, "serviceTag", serviceTag); });
            var originalStorage = Require<FacilityBlueprintSO>("Assets/Settings/World/Demo/DemoStorage.asset");
            // Remove only the feature this installer previously added; existing saved storage seats remain unchanged.
            Edit(originalStorage, s =>
            {
                var features = s.FindProperty("features");
                for (int i = features.arraySize - 1; i >= 0; i--)
                    if (features.GetArrayElementAtIndex(i).objectReferenceValue == dispenser)
                    {
                        features.GetArrayElementAtIndex(i).objectReferenceValue = null;
                        features.DeleteArrayElementAtIndex(i);
                    }
            });
            var medicines = new System.Collections.Generic.HashSet<WorldItemSO>();
            foreach (string path in new[] { Sandbox + "WorldCatalog.asset", "Assets/Settings/World/Demo/DemoCatalog.asset" })
            {
                using var catalog = new SerializedObject(Require<WorldContentCatalogSO>(path));
                var bodies = catalog.FindProperty("bodyPlans");
                for (int i = 0; i < bodies.arraySize; i++)
                {
                    var body = bodies.GetArrayElementAtIndex(i).objectReferenceValue;
                    if (!body) continue;
                    using var bodyData = new SerializedObject(body);
                    var profile = bodyData.FindProperty("healthProfile").objectReferenceValue;
                    if (!profile) continue;
                    using var health = new SerializedObject(profile);
                    var medications = health.FindProperty("medications");
                    for (int j = 0; j < medications.arraySize; j++)
                    {
                        var definition = medications.GetArrayElementAtIndex(j).objectReferenceValue;
                        if (!definition) continue;
                        using var medicine = new SerializedObject(definition);
                        if (medicine.FindProperty("oral").boolValue && medicine.FindProperty("item").objectReferenceValue is WorldItemSO oralItem)
                            medicines.Add(oralItem);
                    }
                }
            }
            var cabinetInventory = Asset<FacilityInventorySO>("Medicine cabinet inventory", s =>
            {
                s.FindProperty("transport").enumValueIndex = (int)DungeonStory.World.Industry.TransportRole.Storage;
                s.FindProperty("capacity").intValue = 16;
                s.FindProperty("offersHauling").boolValue = true;
                var allowed = s.FindProperty("allowedItems"); allowed.arraySize = 0;
                foreach (var medicine in medicines) Append(allowed, medicine);
                var targets = s.FindProperty("replenishmentTargets"); targets.arraySize = 1;
                targets.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = item;
                targets.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 4;
            });
            var cabinet = Asset<FacilityBlueprintSO>("Medicine cabinet", s =>
            {
                using var source = new SerializedObject(originalStorage);
                foreach (string field in new[] { "cells", "portCells", "layer", "support", "providesSupport", "blocksMovement",
                    "requiresEnclosedRoom", "buildSeconds", "materials", "stages", "buildConditions", "productionStaffing" })
                    s.CopyFromSerializedProperty(source.FindProperty(field));
                Text(s, "id", "medicine-cabinet"); Text(s, "displayName", "약품 수령함"); Text(s, "buildCategory", "의료");
                s.FindProperty("cells").arraySize = 1; s.FindProperty("cells").GetArrayElementAtIndex(0).vector2IntValue = Vector2Int.zero;
                var features = s.FindProperty("features"); features.arraySize = 0;
                Append(features, cabinetInventory); Append(features, dispenser);
            });
            Edit(Require<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset"), s =>
            {
                var facilities = s.FindProperty("facilities"); SerializedProperty row = null;
                for (int i = 0; i < facilities.arraySize; i++)
                    if (facilities.GetArrayElementAtIndex(i).FindPropertyRelative("id").stringValue == "demo-medicine-cabinet")
                        return;
                row = facilities.GetArrayElementAtIndex(facilities.arraySize++);
                row.FindPropertyRelative("id").stringValue = "demo-medicine-cabinet";
                row.FindPropertyRelative("definition").objectReferenceValue = cabinet;
                row.FindPropertyRelative("cell").vector2IntValue = new Vector2Int(26, 9);
                row.FindPropertyRelative("stock").arraySize = 0;
            });
            foreach (string path in new[] { Sandbox + "WorldCatalog.asset", "Assets/Settings/World/Demo/DemoCatalog.asset" })
                Edit(Require<WorldContentCatalogSO>(path), s =>
                {
                    Append(s.FindProperty("tags"), itemTag); Append(s.FindProperty("tags"), serviceTag);
                    Append(s.FindProperty("facilities"), cabinet);
                    var routine = s.FindProperty("residentRoutine").objectReferenceValue;
                    if (!routine) throw new InvalidOperationException("Missing medication routine on " + path);
                    Edit(routine, r => Append(r.FindProperty("activities"), activity));
                });
        }

        private static void ConfigureOrganContent(WorldItemSO dressing, BodyCapacitySO breathing)
        {
            var lungSlot = Require<BodySlotSO>(Sandbox + "Human body slots/lung-left.asset");
            var preserved = Asset<PerishabilityProfileSO>("Preserved organ lifetime", s =>
            {
                var source = Require<PerishabilityProfileSO>(Sandbox + "Cultivation/Stew preservation.asset");
                using var original = new SerializedObject(source);
                s.CopyFromSerializedProperty(original.FindProperty("temperatureRates"));
                Text(s, "id", "preservation:transplant-organ"); Number(s, "lifetimeSeconds", 1800);
            });
            var organ = Asset<WorldItemSO>("Preserved left lung", s =>
            {
                Text(s, "id", "item:preserved-left-lung"); Text(s, "displayName", "보존된 왼쪽 폐");
                s.FindProperty("handling").enumValueIndex = (int)WorldItemHandling.Individual;
                s.FindProperty("unitMassGrams").intValue = 500; Ref(s, "preservation", preserved);
            });
            var policy = Asset<BodyGraftPolicySO>("Lung graft compatibility", s =>
            {
                Number(s, "rejectionPerSecond", .001); Number(s, "recoveryPerSecond", .002);
                Number(s, "symptomThreshold", .5); Number(s, "damagePerSecond", .002);
            });
            var tissue = Asset<BodyImplantSO>("Living left lung", s =>
            {
                Text(s, "id", "implant:living-left-lung"); Text(s, "label", "왼쪽 폐");
                s.FindProperty("replacesMissing").boolValue = true; Ref(s, "capacity", breathing);
                s.FindProperty("outputFactor").floatValue = 1; Ref(s, "graftPolicy", policy);
            });
            var preparation = Asset<SurgicalPreparationEffectSO>("Organ surgical preparation", s => Ref(s, "dressing", dressing));
            var removal = Asset<TissueSurgeryEffectSO>("Remove left lung", s =>
            { Ref(s, "tissue", tissue); Ref(s, "preservedOrgan", organ); s.FindProperty("extraction").boolValue = true; });
            var insertion = Asset<TissueSurgeryEffectSO>("Implant left lung", s =>
            { Ref(s, "tissue", tissue); Ref(s, "preservedOrgan", organ); s.FindProperty("extraction").boolValue = false; });
            var extraction = StagedOrganOperation("Left lung extraction", "surgery:extract-left-lung", "왼쪽 폐 적출", preparation, removal, "적출");
            var implantation = StagedOrganOperation("Left lung implantation", "surgery:implant-left-lung", "왼쪽 폐 이식", preparation, insertion, "이식");
            foreach (string path in new[] { Sandbox + "WorldCatalog.asset", "Assets/Settings/World/Demo/DemoCatalog.asset" })
            {
                Edit(Require<WorldContentCatalogSO>(path), catalog =>
                {
                    bool bound = false;
                    var bodies = catalog.FindProperty("bodyPlans");
                    for (int i = 0; i < bodies.arraySize; i++)
                    {
                        var body = bodies.GetArrayElementAtIndex(i).objectReferenceValue as BodyPlanSO;
                        if (!body) throw new InvalidOperationException("Missing body in " + path);
                        Edit(body, data =>
                        {
                            if (!data.FindProperty("pregnancy").objectReferenceValue) return;
                            if (!body.ContainsSlot(lungSlot)) throw new InvalidOperationException("Pregnancy-enabled body lacks the authored left lung slot: " + AssetDatabase.GetAssetPath(body));
                            var biologyField = data.FindProperty("biology");
                            var biology = biologyField.objectReferenceValue as BodyBiologySO;
                            if (!biology)
                            {
                                biology = Asset<BodyBiologySO>("Human biology", s => { Text(s, "id", "biology:human"); Text(s, "label", "인간 생물학"); });
                                biologyField.objectReferenceValue = biology;
                            }
                            Edit(policy, s => Append(s.FindProperty("compatibleBiologies"), biology));
                            var implants = data.FindProperty("implants"); SerializedProperty binding = null;
                            for (int j = 0; j < implants.arraySize; j++)
                                if (implants.GetArrayElementAtIndex(j).FindPropertyRelative("implant").objectReferenceValue == tissue)
                                { binding = implants.GetArrayElementAtIndex(j); break; }
                            if (binding == null)
                            { binding = implants.GetArrayElementAtIndex(implants.arraySize++); binding.FindPropertyRelative("implant").objectReferenceValue = tissue; binding.FindPropertyRelative("slots").arraySize = 0; }
                            Append(binding.FindPropertyRelative("slots"), lungSlot);
                            var native = data.FindProperty("nativeTissues"); bool exists = false;
                            for (int j = 0; j < native.arraySize; j++)
                            {
                                var entry = native.GetArrayElementAtIndex(j);
                                if (entry.FindPropertyRelative("slot").objectReferenceValue != lungSlot) continue;
                                if (entry.FindPropertyRelative("implant").objectReferenceValue != tissue)
                                    throw new InvalidOperationException("An existing native left lung definition must be preserved: " + AssetDatabase.GetAssetPath(body));
                                exists = true;
                            }
                            if (!exists)
                            { var entry = native.GetArrayElementAtIndex(native.arraySize++); entry.FindPropertyRelative("slot").objectReferenceValue = lungSlot; entry.FindPropertyRelative("implant").objectReferenceValue = tissue; }
                            bound = true;
                        });
                    }
                    if (!bound) throw new InvalidOperationException("Catalog has no pregnancy-enabled body for lung surgery: " + path);
                    Append(catalog.FindProperty("items"), organ);
                    Append(catalog.FindProperty("surgeries"), extraction); Append(catalog.FindProperty("surgeries"), implantation);
                });
            }
            Edit(Require<FacilityInventorySO>("Assets/Settings/World/Demo/DemoStorageInventory.asset"), s => ExtendAllowed(s, organ));
        }

        private static SurgerySO StagedOrganOperation(string file, string id, string label,
            SurgeryEffectSO preparation, SurgeryEffectSO action, string actionLabel) => Asset<SurgerySO>(file, s =>
        {
            Text(s, "id", id); Text(s, "displayName", label);
            var stages = s.FindProperty("stages"); stages.arraySize = 2;
            for (int i = 0; i < 2; i++)
            {
                var stage = stages.GetArrayElementAtIndex(i);
                stage.FindPropertyRelative("label").stringValue = i == 0 ? "수술 준비" : actionLabel;
                stage.FindPropertyRelative("workSeconds").doubleValue = i == 0 ? 3 : 12;
                stage.FindPropertyRelative("effect").objectReferenceValue = i == 0 ? preparation : action;
                stage.FindPropertyRelative("requiredItemCount").intValue = 1;
                stage.FindPropertyRelative("baseSuccess").doubleValue = 1;
            }
        });

        private static void ConfigureBody(BodyPlanSO body, BodySubstanceSO[] substances, BodyMedicationSO[] medications,
            BodyPathogenSO pathogen, BodyVaccineSO vaccine, WoundIllnessSO fever, BodyPregnancyComplicationSO complication, WoundIllnessSO condition)
        {
            Edit(body, s =>
            {
                Append(s.FindProperty("woundIllnesses"), fever);
                bool pregnant = s.FindProperty("pregnancy").objectReferenceValue;
                if (pregnant) Append(s.FindProperty("woundIllnesses"), condition);
                var binding = s.FindProperty("healthProfile");
                var profile = binding.objectReferenceValue as BodyHealthProfileSO;
                if (!profile)
                {
                    string key = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(body));
                    profile = Asset<BodyHealthProfileSO>("Profile-" + key, _ => { }); binding.objectReferenceValue = profile;
                }
                Edit(profile, p =>
                {
                    foreach (var substance in substances) Append(p.FindProperty("substances"), substance);
                    foreach (var medication in medications) Append(p.FindProperty("medications"), medication);
                    Append(p.FindProperty("pathogens"), pathogen); Append(p.FindProperty("vaccines"), vaccine);
                    if (pregnant) Append(p.FindProperty("complications"), complication);
                });
            });
        }

        private static void ConfigureBench(SerializedObject catalog, FacilityRecipeSO[] recipes, params WorldItemSO[] items)
        {
            var facilities = catalog.FindProperty("facilities"); bool found = false;
            for (int i = 0; i < facilities.arraySize; i++)
            {
                var bench = facilities.GetArrayElementAtIndex(i).objectReferenceValue as FacilityBlueprintSO;
                if (!bench || bench.Id != "research-bench") continue;
                found = true;
                Edit(bench, b =>
                {
                    var features = b.FindProperty("features"); bool inventory = false;
                    for (int j = 0; j < features.arraySize; j++)
                        if (features.GetArrayElementAtIndex(j).objectReferenceValue is FacilityInventorySO stock)
                        { inventory = true; Edit(stock, s => ExtendAllowed(s, items)); }
                    if (!inventory) throw new InvalidOperationException("Research bench lacks inventory.");
                    foreach (var recipe in recipes) Append(features, recipe);
                });
            }
            if (!found) throw new InvalidOperationException("Catalog lacks a research bench.");
        }

        private static WorldItemSO Item(string file, string id, string label) => Asset<WorldItemSO>(file, s =>
        { Text(s, "id", id); Text(s, "displayName", label); s.FindProperty("unitMassGrams").intValue = 50; });
        private static WoundIllnessSO Illness(string file, string id, string label, BodyCapacitySO capacity, IllnessTriggerSO trigger, float factor) => Asset<WoundIllnessSO>(file, s =>
        { Text(s, "id", id); Text(s, "label", label); Ref(s, "affectedCapacity", capacity); Ref(s, "trigger", trigger); s.FindProperty("capacityFactor").floatValue = factor; });
        private static SurgerySO Operation(string file, string id, string label, SurgeryEffectSO effect) => Asset<SurgerySO>(file, s =>
        { Text(s, "id", id); Text(s, "displayName", label); Ref(s, "effect", effect); Number(s, "workSeconds", 6); Number(s, "baseSuccess", 1); });
        private static FacilityRecipeSO Recipe(string file, string key, WorldItemSO output, WorldItemSO dressing, WorldItemSO water) => Asset<FacilityRecipeSO>(file, s =>
        {
            Text(s, "recipeKey", key); s.FindProperty("seconds").floatValue = 12;
            WorldContentAssetSetup.Amounts(s, "inputs", (dressing, 1), (water, 1));
            WorldContentAssetSetup.Amounts(s, "outputs", (output, 1));
        });
        private static void CapacityFactor(SerializedObject data, string field, BodyCapacitySO capacity, double factor)
        {
            var effects = data.FindProperty(field); effects.arraySize = 1;
            effects.GetArrayElementAtIndex(0).FindPropertyRelative("capacity").objectReferenceValue = capacity;
            effects.GetArrayElementAtIndex(0).FindPropertyRelative("factor").doubleValue = factor;
        }
        private static void ExtendAllowed(SerializedObject data, params WorldItemSO[] items)
        { var allowed = data.FindProperty("allowedItems"); if (allowed.arraySize > 0) foreach (var item in items) Append(allowed, item); }
        private static void AddInitialStock(SerializedProperty stock, WorldItemSO item, int count)
        {
            for (int i = 0; i < stock.arraySize; i++) if (stock.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue == item) return;
            var row = stock.GetArrayElementAtIndex(stock.arraySize++); row.FindPropertyRelative("item").objectReferenceValue = item; row.FindPropertyRelative("count").intValue = count;
        }
        private static void Append(SerializedProperty list, Object value)
        { for (int i = 0; i < list.arraySize; i++) if (list.GetArrayElementAtIndex(i).objectReferenceValue == value) return; list.GetArrayElementAtIndex(list.arraySize++).objectReferenceValue = value; }
        private static void Ref(SerializedObject data, string field, Object value) => data.FindProperty(field).objectReferenceValue = value;
        private static void Text(SerializedObject data, string field, string value) => data.FindProperty(field).stringValue = value;
        private static void Number(SerializedObject data, string field, double value) => data.FindProperty(field).doubleValue = value;
        private static void Edit(Object target, Action<SerializedObject> configure)
        { using var data = new SerializedObject(target); configure(data); if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(target); }
        private static T Asset<T>(string name, Action<SerializedObject> configure) where T : ScriptableObject
        {
            string path = Root + "/" + name + ".asset";
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing) return existing as T ?? throw new InvalidOperationException("Unexpected health asset type: " + path);
            var asset = ScriptableObject.CreateInstance<T>();
            try { using var data = new SerializedObject(asset); configure(data); data.ApplyModifiedPropertiesWithoutUndo(); AssetDatabase.CreateAsset(asset, path); return asset; }
            catch { Object.DestroyImmediate(asset); throw; }
        }
        private static T Require<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path)
            ?? throw new InvalidOperationException("Missing health authoring input: " + path);
    }
}
