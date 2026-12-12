using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using DungeonStory.World.Customs;
using DungeonStory.World.Quests;
using DungeonStory.World.Quests.Integration;
using DungeonStory.World.Residents;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static class DiningCultureAssetSetup
    {
        public const string Root = QuestTrapContentAuthoring.Root;
        public const string Folder = Root + "/DiningCulture";
        public const string KnowledgeId = "knowledge:picture-book-dining";
        public const string CustomId = "custom:picture-book-dining";
        public const string ObservationId = "observation:human-meal";
        public const string ObservationQuestId = "quest:observe-human-meal";
        public const string ObserveActionKey = "observe-meal";

        public static string[] MigrateActivityConditions()
        {
            const string customPath = Folder + "/Picture book dining practice.asset";
            const string observationPath = Folder + "/Watch a human eating.asset";
            const string mealPath = Root + "/Eat a meal.asset";
            const string conditionPath = Folder + "/Dining activity condition.asset";
            // Validate every source and destination before creating or modifying any asset.
            void RequireIdentity(string path, string guid)
            {
                if (AssetDatabase.AssetPathToGUID(path) != guid)
                    throw new InvalidOperationException("Unexpected legacy dining asset identity: " + path);
            }
            RequireIdentity(customPath, "b87593181ac7c114480a982c1c63da5e");
            RequireIdentity(observationPath, "d4b32da5f6fee9640a58a3688430e761");
            RequireIdentity(mealPath, "9ab6e1414d7bbb24f9b9b8e8ca493355");
            var custom = Load<DiningCustomSO>(customPath);
            var observation = Load<HumanObservationSO>(observationPath);
            var meal = Load<ResidentActivitySO>(mealPath);
            using var customData = new SerializedObject(custom);
            using var observationData = new SerializedObject(observation);
            if (Field(customData, "id").stringValue != CustomId || observation.Id != ObservationId || meal.Id != "activity:eat")
                throw new InvalidOperationException("Unexpected legacy dining definition ID.");
            var customCondition = Field(customData, "condition");
            var observationCondition = Field(observationData, "condition");
            bool migrateCustom = customCondition.objectReferenceValue == null;
            bool migrateObservation = observationCondition.objectReferenceValue == null;
            var existing = AssetDatabase.LoadMainAssetAtPath(conditionPath);
            var condition = existing as CustomActivityConditionSO;
            if (existing != null)
            {
                if (condition == null) throw new InvalidOperationException("Unexpected dining condition asset type: " + conditionPath);
                using var data = new SerializedObject(condition);
                if (Field(data, "kind").enumValueIndex != (int)ResidentActivityKind.Consumption ||
                    Field(data, "activity").objectReferenceValue != meal)
                    throw new InvalidOperationException("Existing dining condition conflicts with the legacy meal: " + conditionPath);
            }
            else if (!string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(conditionPath)))
                throw new InvalidOperationException("Dining condition asset is unavailable: " + conditionPath);
            if (!migrateCustom && !migrateObservation) return Array.Empty<string>();
            var changed = new List<string>();
            if (condition == null)
            {
                condition = ScriptableObject.CreateInstance<CustomActivityConditionSO>();
                condition.name = "Dining activity condition";
                using (var data = new SerializedObject(condition))
                {
                    Field(data, "kind").enumValueIndex = (int)ResidentActivityKind.Consumption;
                    Field(data, "activity").objectReferenceValue = meal;
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                AssetDatabase.CreateAsset(condition, conditionPath);
                changed.Add(conditionPath);
            }
            if (migrateCustom)
            {
                customCondition.objectReferenceValue = condition;
                customData.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(custom);
                changed.Add(customPath);
            }
            if (migrateObservation)
            {
                observationCondition.objectReferenceValue = condition;
                observationData.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(observation);
                changed.Add(observationPath);
            }
            foreach (string path in changed) AssetDatabase.SaveAssetIfDirty(AssetDatabase.LoadMainAssetAtPath(path));
            return changed.ToArray();
        }

        [MenuItem("DungeonStory/Content/Ensure Dining Culture Content")]
        public static void Ensure()
        {
            QuestTrapContentAuthoring.EnsureContent();
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder(Root, "DiningCulture");
            // The first authoring pass used a research-completion condition. The quest prerequisite replaces that unused draft.
            string superseded = Folder + "/Knows picture book dining.asset";
            if (AssetDatabase.AssetPathToGUID(superseded) == "3397f5b1a7bd903489d7a29ec700807c" && !AssetDatabase.DeleteAsset(superseded))
                throw new InvalidOperationException("Cannot remove the unused dining condition draft.");
            var catalog = Load<WorldContentCatalogSO>(Root + "/WorldCatalog.asset");
            var diningQuest = Load<QuestDefinitionSO>(QuestTrapContentAuthoring.Folder + "/Decorate our dining room.asset");
            var arrangement = Load<RoomArrangementSO>(QuestTrapContentAuthoring.Folder + "/Red cloth and vase dining arrangement.asset");
            var facilitySlot = Load<QuestTargetSlotSO>(QuestTrapContentAuthoring.Folder + "/Quest work or dining facility slot.asset");
            var meal = Load<ResidentActivitySO>(Root + "/Eat a meal.asset");
            var human = Load<BodyPlanSO>(Root + "/Human body.asset");
            var knowledge = Asset<ResearchProjectSO>("Picture book dining knowledge", data =>
            {
                Field(data, "id").stringValue = KnowledgeId;
                Field(data, "label").stringValue = "그림책에서 배운 식사 풍습";
                Field(data, "requiredWork").doubleValue = 10;
            });
            var happy = Mood("Happy with picture book dining", "mood:picture-book-dining", .08);
            var curious = Mood("Curious about human meals", "mood:human-meal-curiosity", .06);
            var anxious = Mood("Uneasy under watching eyes", "mood:watched-while-eating", -.08);
            var mealCondition = Asset<CustomActivityConditionSO>("Dining activity condition", data =>
            {
                Field(data, "kind").enumValueIndex = (int)ResidentActivityKind.Consumption;
                Field(data, "activity").objectReferenceValue = meal;
            });
            var custom = Asset<DiningCustomSO>("Picture book dining practice", data =>
            {
                Field(data, "id").stringValue = CustomId;
                Field(data, "label").stringValue = "그림책의 식사 풍습 따라 하기";
                Field(data, "knowledge").objectReferenceValue = knowledge;
                Field(data, "condition").objectReferenceValue = mealCondition;
                Field(data, "room").objectReferenceValue = arrangement;
                Field(data, "seconds").doubleValue = 3;
                Field(data, "mood").objectReferenceValue = happy;
                Field(data, "narration").stringValue = "그림책처럼 꾸민 식당에서 식사 풍습을 따라 했다. 제법 근사한 식사라 기분이 좋아졌다.";
            });
            var observation = Asset<HumanObservationSO>("Watch a human eating", data =>
            {
                Field(data, "id").stringValue = ObservationId;
                Field(data, "label").stringValue = "인간의 식사 구경하기";
                Field(data, "knowledge").objectReferenceValue = knowledge;
                Field(data, "bodyPlan").objectReferenceValue = human;
                Field(data, "condition").objectReferenceValue = mealCondition;
                // The shared arrangement checks the prison anchor's room for the actual decorated table.
                Field(data, "room").objectReferenceValue = arrangement;
                Field(data, "actionKey").stringValue = ObserveActionKey;
                Field(data, "seconds").doubleValue = 4;
                Field(data, "capacity").intValue = 3;
                Field(data, "favor").doubleValue = 1;
                Field(data, "observerMood").objectReferenceValue = curious;
                Field(data, "captiveMood").objectReferenceValue = anxious;
                Field(data, "observerNarration").stringValue = "인간이 음식을 먹는 모습을 가까이서 지켜봤다. 그림책에서 본 동작을 직접 보니 흥미로웠다.";
                Field(data, "captiveNarration").stringValue = "식사하는 동안 구경꾼들의 시선을 받았다. 음식을 먹는 모습까지 지켜보는 눈길에 마음이 불편했다.";
            });
            var knowledgeReward = Asset<QuestKnowledgeRewardSO>("Learn picture book dining", data =>
            {
                Field(data, "key").stringValue = "picture-book-dining";
                Field(data, "label").stringValue = "그림책의 식사 풍습 습득";
                Field(data, "research").objectReferenceValue = knowledge;
            });
            Append(diningQuest, "rewards", knowledgeReward);
            Edit(diningQuest, data => Field(data, "description").stringValue =
                "그림책처럼 식당을 꾸며 주세요. 선택한 식탁이 있는 방에 4인석을 마련하고, 그 식탁에 빨간 식탁보와 탁상 꽃병을 함께 설치해 주세요. 완성하면 그림책의 식사 풍습을 배웁니다.");
            var knowsDining = Asset<QuestPrerequisiteConditionSO>("After picture book dining request", data =>
                Field(data, "prerequisite").objectReferenceValue = diningQuest);
            var observed = Asset<MealObservationObjectiveSO>("Observe an actual human meal", data =>
            {
                Field(data, "key").stringValue = "observe-human-meal";
                Field(data, "label").stringValue = "선택한 포획 시설에서 인간의 실제 식사를 끝까지 구경하기";
                Field(data, "required").doubleValue = 1;
                Field(data, "targetSlot").objectReferenceValue = facilitySlot;
                Field(data, "observation").objectReferenceValue = observation;
                Field(data, "targetOnly").boolValue = true;
                Field(data, "issuerOnly").boolValue = false;
            });
            var followup = Asset<QuestDefinitionSO>("Watch the human dining custom", data =>
            {
                Field(data, "id").stringValue = ObservationQuestId;
                Field(data, "title").stringValue = "인간의 식사를 구경하고 싶어요";
                Field(data, "description").stringValue = "그림책의 풍습을 따라 해 보니 실제 인간의 식사가 궁금해졌어요. 빨간 식탁보와 꽃병을 놓은 4인 식탁을 포획 시설과 같은 방에 마련하고 음식을 공급해 주세요. 손님이 찾아가 식사를 구경하면 의뢰가 완료됩니다.";
                Field(data, "offerCondition").objectReferenceValue = knowsDining;
                Field(data, "acceptCondition").objectReferenceValue = knowsDining;
                Refs(Field(data, "targetSlots"), facilitySlot);
                var stages = Field(data, "stages"); stages.arraySize = 1;
                var stage = stages.GetArrayElementAtIndex(0);
                stage.FindPropertyRelative("key").stringValue = "watch";
                stage.FindPropertyRelative("policy").enumValueIndex = (int)QuestStagePolicy.All;
                Refs(stage.FindPropertyRelative("objectives"), observed);
            });
            DiningCultureCatalogSO culture;
            using (var data = new SerializedObject(catalog)) culture = Field(data, "diningCulture").objectReferenceValue as DiningCultureCatalogSO;
            if (!culture) culture = Asset<DiningCultureCatalogSO>("Dining culture catalog", _ => { });
            Append(culture, "customs", custom); Append(culture, "observations", observation);
            ResearchCatalogSO research; QuestCatalogSO quests; ResidentRoutineSO routine;
            using (var data = new SerializedObject(catalog))
            {
                research = Field(data, "research").objectReferenceValue as ResearchCatalogSO;
                quests = Field(data, "quests").objectReferenceValue as QuestCatalogSO;
                routine = Field(data, "residentRoutine").objectReferenceValue as ResidentRoutineSO;
            }
            if (!research || !quests || !routine) throw new InvalidOperationException("Dining culture requires registered research, quests and resident routines.");
            Append(research, "projects", knowledge); Append(quests, "quests", followup);
            Append(catalog, "bodyPlans", human);
            Edit(catalog, data => Field(data, "diningCulture").objectReferenceValue = culture);
            InstallCustomerAction(routine);
            InstallPrisonMeals();
            AssetDatabase.SaveAssets();
            Debug.Log("Dining culture content ensured: furnishing quest knowledge, practiced meals and real human meal observation.");
        }

        private static void InstallPrisonMeals()
        {
            var custody = Load<FacilityPrisonSO>(Root + "/Stonecutting and custody.asset");
            Edit(custody, data => Field(data, "mealSeconds").floatValue = 20);
            var food = Load<WorldItemSO>(Root + "/PreservedFood.asset");
            var storage = Load<FacilityInventorySO>(Root + "/Prison workshop storage.asset");
            Append(storage, "allowedItems", food);
            Edit(storage, data =>
            {
                var targets = Field(data, "replenishmentTargets");
                for (int i = 0; i < targets.arraySize; i++)
                    if (targets.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue == food) return;
                int index = targets.arraySize++;
                var row = targets.GetArrayElementAtIndex(index);
                row.FindPropertyRelative("item").objectReferenceValue = food;
                row.FindPropertyRelative("units").intValue = 4;
            });
        }

        private static void InstallCustomerAction(ResidentRoutineSO routine)
        {
            CharacterRoleTreeSO tree;
            using (var data = new SerializedObject(routine)) tree = Field(data, "customerTree").objectReferenceValue as CharacterRoleTreeSO;
            if (!tree) throw new InvalidOperationException("Missing customer role tree.");
            var observe = RoleAction("Customer observes a human meal", ObserveActionKey);
            Edit(tree, data =>
            {
                var entries = new List<Object>();
                var behaviors = Field(data, "behaviors");
                if (behaviors.arraySize != 0)
                    for (int i = 0; i < behaviors.arraySize; i++) entries.Add(behaviors.GetArrayElementAtIndex(i).objectReferenceValue);
                else
                {
                    var branches = Field(data, "branches");
                    for (int i = 0; i < branches.arraySize; i++)
                    {
                        var kind = (CharacterActionKind)branches.GetArrayElementAtIndex(i).intValue;
                        entries.Add(RoleAction("Customer action " + kind, CharacterActionKeys.FromLegacy(kind)));
                    }
                }
                int shop = -1;
                for (int i = entries.Count - 1; i >= 0; i--)
                    if (entries[i] == observe) entries.RemoveAt(i);
                for (int i = 0; i < entries.Count; i++)
                {
                    if (entries[i] is CharacterRoleActionSO action)
                    {
                        using var fields = new SerializedObject(action);
                        if (Field(fields, "actionKey").stringValue == CharacterActionKeys.VisitShop) shop = i;
                    }
                }
                if (shop < 0) throw new InvalidOperationException("Customer tree needs an explicit shop action to place observation before shopping.");
                entries.Insert(shop, observe);
                Refs(behaviors, entries.ToArray());
            });
        }

        private static CharacterRoleActionSO RoleAction(string name, string key) => Asset<CharacterRoleActionSO>(name, data => Field(data, "actionKey").stringValue = key);
        private static ResidentMoodEffectSO Mood(string name, string id, double amount) => Asset<ResidentMoodEffectSO>(name, data =>
        { Field(data, "id").stringValue = id; Field(data, "amount").doubleValue = amount; Field(data, "seconds").doubleValue = 120; });
        private static SerializedProperty Field(SerializedObject data, string name) => data.FindProperty(name) ?? throw new InvalidOperationException("Missing dining culture field: " + name);
        private static T Load<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing dining culture dependency: " + path);
        private static void Refs(SerializedProperty rows, params Object[] values)
        { rows.arraySize = values.Length; for (int i = 0; i < values.Length; i++) rows.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; }
        private static void Edit(Object value, Action<SerializedObject> configure)
        { using var data = new SerializedObject(value); configure(data); if (data.ApplyModifiedPropertiesWithoutUndo()) EditorUtility.SetDirty(value); }
        private static T Asset<T>(string name, Action<SerializedObject> configure) where T : ScriptableObject
        {
            string path = Folder + "/" + name + ".asset";
            var value = AssetDatabase.LoadMainAssetAtPath(path);
            if (value && !(value is T)) throw new InvalidOperationException("Unexpected content type: " + path);
            if (!value)
            {
                var created = ScriptableObject.CreateInstance<T>(); created.name = name;
                Edit(created, configure); AssetDatabase.CreateAsset(created, path); return created;
            }
            Edit(value, configure); return (T)value;
        }
        private static void Append(Object value, string field, params Object[] additions) => Edit(value, data =>
        {
            var rows = Field(data, field);
            foreach (var entry in additions) WorldPassageAssetSetup.Append(rows, entry);
        });
    }
}
