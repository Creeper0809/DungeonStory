using System;
using DungeonStory.World.Content;
using DungeonStory.World.Quests;
using DungeonStory.World.Quests.Integration;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;
namespace DungeonStory.World.Editor
{
    public static class QuestTrapContentAuthoring
    {
        public const string Root = "Assets/Settings/World/SandboxContent";
        public const string Folder = Root + "/Quests";
        public const string Cloth = "quest:red-cloth", Vase = "quest:table-vase", Table = "quest:dining-table", Bench = "quest:furnishing-bench";
        public const string RoomQuest = "quest:decorate-dining-room", ProductionQuest = "quest:produce-six-vases";
        [MenuItem("DungeonStory/Content/Ensure Quest Furnishing Content")]
        public static void EnsureContent()
        {
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder(Root, "Quests");
            var catalog = Load<WorldContentCatalogSO>(Root + "/WorldCatalog.asset");
            var wood = Load<WorldItemSO>(Root + "/Wood.asset"); var stone = Load<WorldItemSO>(Root + "/Stone.asset");
            var clothTag = Asset<WorldTagSO>("Tablecloth tag", data => Field(data, "id").stringValue = "#tablecloth");
            var vaseTag = Asset<WorldTagSO>("Vase tag", data => Field(data, "id").stringValue = "#vase");
            var tableTag = Asset<WorldTagSO>("Dining furnishing tag", data => Field(data, "id").stringValue = "#dining-furnishing");
            var cloth = Asset<WorldItemSO>("Red tablecloth", data =>
            { Field(data, "id").stringValue = Cloth; Field(data, "displayName").stringValue = "빨간 식탁보"; Refs(Field(data, "tags"), clothTag); });
            var vase = Asset<WorldItemSO>("Table vase", data =>
            { Field(data, "id").stringValue = Vase; Field(data, "displayName").stringValue = "탁상 꽃병"; Refs(Field(data, "tags"), vaseTag); });
            var storage = Asset<FacilityInventorySO>("Furnishing storage", data => Field(data, "capacity").intValue = 12);
            var benchStorage = Asset<FacilityInventorySO>("Furnishing workbench storage", data => { Field(data, "capacity").intValue = 24; Field(data, "offersHauling").boolValue = true; });
            var seats = Asset<FacilitySeatsSO>("Four dining seats", data => Field(data, "count").intValue = 4);
            var furnishing = Asset<FacilityFurnishingSO>("Dining table furnishing", data =>
            {
                Refs(Field(data, "tags"), tableTag);
                var slots = Field(data, "attachmentSlots"); slots.arraySize = 2;
                Slot(slots.GetArrayElementAtIndex(0), "cloth", cloth, clothTag);
                Slot(slots.GetArrayElementAtIndex(1), "vase", vase, vaseTag);
            });
            var clothRecipe = Recipe("Weave red tablecloth", "red-cloth", wood, cloth, 2);
            var vaseRecipe = Recipe("Shape table vase", "table-vase", stone, vase, 1);
            var table = Blueprint("Quest dining table", Table, wood, storage, seats, furnishing,
                Legacy.LegacyFacilityServiceAuthoring.RequireOrCreateDining());
            var bench = Blueprint("Furnishing workbench", Bench, wood, benchStorage, clothRecipe, vaseRecipe);
            Edit(bench, data => Field(data, "productionStaffing").enumValueIndex = 1);
            var arrangement = Asset<RoomArrangementSO>("Red cloth and vase dining arrangement", data =>
            {
                var requirements = Field(data, "requirements"); requirements.arraySize = 1;
                var row = requirements.GetArrayElementAtIndex(0);
                row.FindPropertyRelative("key").stringValue = "four-seat-table";
                row.FindPropertyRelative("facility").objectReferenceValue = table;
                row.FindPropertyRelative("count").intValue = 1;
                row.FindPropertyRelative("minimumUsableSeats").intValue = 4;
                var related = row.FindPropertyRelative("related"); related.arraySize = 2;
                Related(related.GetArrayElementAtIndex(0), "red-cloth", cloth, clothTag);
                Related(related.GetArrayElementAtIndex(1), "table-vase", vase, vaseTag);
            });
            var goalSlot = Asset<QuestTargetSlotSO>("Quest work or dining facility slot", data =>
            { Field(data, "key").stringValue = QuestBinding.DefaultTargetSlot; Field(data, "label").stringValue = "목표 시설"; Field(data, "ownerKind").enumValueIndex = (int)QuestTargetKind.Facility; });
            var rewardSlot = Asset<QuestTargetSlotSO>("Quest reward warehouse slot", data =>
            { Field(data, "key").stringValue = "reward-store"; Field(data, "label").stringValue = "보상 받을 창고"; Field(data, "ownerKind").enumValueIndex = (int)QuestTargetKind.Facility; });
            var moodEffect = Asset<ResidentMoodEffectSO>("Pleased with dining room", data =>
            { Field(data, "id").stringValue = "quest:pleased-dining"; Field(data, "amount").doubleValue = .08; Field(data, "seconds").doubleValue = 120; });
            var moodReward = Asset<QuestMoodRewardSO>("Dining gratitude", data =>
            { Reward(data, "gratitude", "의뢰인의 만족 +8% · 120초"); Field(data, "effect").objectReferenceValue = moodEffect; });
            var itemReward = Asset<QuestItemRewardSO>("Dining wood reward", data =>
            { Reward(data, "wood", "목재 2개"); Field(data, "item").objectReferenceValue = wood; Field(data, "units").intValue = 2; Field(data, "targetSlot").objectReferenceValue = rewardSlot; });
            var roomGoal = Asset<RoomArrangementObjectiveSO>("Arrange dining objective", data =>
            { Objective(data, "decorate", "선택한 방의 4인 식탁에 빨간 식탁보와 꽃병 설치", 1); Field(data, "arrangement").objectReferenceValue = arrangement; Field(data, "targetSlot").objectReferenceValue = goalSlot; });
            var produceGoal = Asset<ProducedItemObjectiveSO>("Produce six vase objective", data =>
            { Objective(data, "six-vases", "선택한 작업대에서 탁상 꽃병 6개 제작", 6); Field(data, "item").objectReferenceValue = vase; Field(data, "atBoundFacility").boolValue = true; Field(data, "targetSlot").objectReferenceValue = goalSlot; });
            var roomQuest = Quest("Decorate our dining room", RoomQuest, "우리 식당을 꾸며 주세요",
                "선택한 식탁이 있는 방에 4인석을 마련하고, 그 식탁에 빨간 식탁보와 탁상 꽃병을 함께 설치해 주세요. 보관 중인 장식은 세지 않습니다.", roomGoal, itemReward, moodReward);
            var produceQuest = Quest("Six table vases", ProductionQuest, "꽃병 여섯 개가 필요해요",
                "선택한 작업대에서 탁상 꽃병 6개를 새로 만들어 주세요. 의뢰 수락 이후에 완료한 제작을 셉니다.", produceGoal, itemReward, moodReward);
            Edit(roomQuest, data => Refs(Field(data, "targetSlots"), goalSlot, rewardSlot));
            Edit(produceQuest, data => Refs(Field(data, "targetSlots"), goalSlot, rewardSlot));
            const string referencePath = Folder + "/DiningReference.png";
            AssetDatabase.ImportAsset(referencePath, ImportAssetOptions.ForceSynchronousImport);
            var importer = AssetImporter.GetAtPath(referencePath) as TextureImporter;
            if (importer == null) throw new InvalidOperationException("Missing dining reference illustration.");
            if (importer.textureType != TextureImporterType.Sprite || importer.maxTextureSize != 1024)
            {
                importer.textureType = TextureImporterType.Sprite; importer.spriteImportMode = SpriteImportMode.Single;
                importer.maxTextureSize = 1024; importer.mipmapEnabled = false; importer.SaveAndReimport();
            }
            using (var data = new SerializedObject(roomQuest))
            { Field(data, "referencePicture").objectReferenceValue = Load<Sprite>(referencePath); data.ApplyModifiedPropertiesWithoutUndo(); }
            Append(catalog, "tags", clothTag, vaseTag, tableTag); Append(catalog, "items", cloth, vase); Append(catalog, "facilities", table, bench);
            QuestCatalogSO quests;
            using (var data = new SerializedObject(catalog)) quests = Field(data, "quests").objectReferenceValue as QuestCatalogSO;
            if (!quests)
            {
                quests = Asset<QuestCatalogSO>("Quest catalog", _ => { });
                Edit(catalog, data => Field(data, "quests").objectReferenceValue = quests);
            }
            Append(quests, "quests", roomQuest, produceQuest);
            AssetDatabase.SaveAssets();
            Debug.Log("Quest furnishing content ensured through Editor APIs; existing catalog entries preserved.");
        }
        private static void Slot(SerializedProperty row, string key, WorldItemSO item, WorldTagSO tag)
        { row.FindPropertyRelative("id").stringValue = key; Refs(row.FindPropertyRelative("allowedItems"), item); Refs(row.FindPropertyRelative("tags"), tag); }
        private static void Related(SerializedProperty row, string key, WorldItemSO item, WorldTagSO tag)
        {
            row.FindPropertyRelative("key").stringValue = key; row.FindPropertyRelative("item").objectReferenceValue = item;
            row.FindPropertyRelative("facility").objectReferenceValue = null; row.FindPropertyRelative("count").intValue = 1;
            row.FindPropertyRelative("relation").enumValueIndex = (int)DungeonStory.World.Industry.RoomArrangementRelation.On;
            Refs(row.FindPropertyRelative("tags"), tag);
        }
        private static FacilityRecipeSO Recipe(string name, string key, WorldItemSO input, WorldItemSO output, int units) => Asset<FacilityRecipeSO>(name, data =>
        { Field(data, "recipeKey").stringValue = key; Field(data, "seconds").floatValue = 2; Amount(Field(data, "inputs"), input, units); Amount(Field(data, "outputs"), output, 1); });
        private static FacilityBlueprintSO Blueprint(string name, string id, WorldItemSO wood, params FacilityFeatureSO[] features) => Asset<FacilityBlueprintSO>(name, data =>
        { Field(data, "id").stringValue = id; Amount(Field(data, "materials"), wood, 2); Refs(Field(data, "features"), features); });
        private static QuestDefinitionSO Quest(string name, string id, string title, string description, QuestObjectiveSO goal, params QuestRewardSO[] rewards) => Asset<QuestDefinitionSO>(name, data =>
        {
            Field(data, "id").stringValue = id; Field(data, "title").stringValue = title; Field(data, "description").stringValue = description;
            var stages = Field(data, "stages"); stages.arraySize = 1; var stage = stages.GetArrayElementAtIndex(0);
            stage.FindPropertyRelative("key").stringValue = "complete"; stage.FindPropertyRelative("policy").enumValueIndex = (int)QuestStagePolicy.All;
            Refs(stage.FindPropertyRelative("objectives"), goal); Refs(Field(data, "rewards"), rewards);
        });
        private static void Objective(SerializedObject data, string key, string label, double required)
        { Field(data, "key").stringValue = key; Field(data, "label").stringValue = label; Field(data, "required").doubleValue = required; }
        private static void Reward(SerializedObject data, string key, string label)
        { Field(data, "key").stringValue = key; Field(data, "label").stringValue = label; }
        private static void Amount(SerializedProperty rows, WorldItemSO item, int count)
        { rows.arraySize = 1; var row = rows.GetArrayElementAtIndex(0); row.FindPropertyRelative("item").objectReferenceValue = item; row.FindPropertyRelative("units").intValue = count; }
        private static T Load<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing content: " + path);
        private static SerializedProperty Field(SerializedObject data, string name) => data.FindProperty(name) ?? throw new InvalidOperationException("Missing authored field " + name);
        private static void Refs(SerializedProperty rows, params Object[] values)
        { rows.arraySize = values.Length; for (int i = 0; i < values.Length; i++) rows.GetArrayElementAtIndex(i).objectReferenceValue = values[i]; }
        private static void Edit(Object value, Action<SerializedObject> configure)
        { using var data = new SerializedObject(value); configure(data); data.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(value); }
        private static T Asset<T>(string name, Action<SerializedObject> configure) where T : ScriptableObject
        {
            string path = Folder + "/" + name + ".asset";
            var value = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!value) { value = ScriptableObject.CreateInstance<T>(); value.name = name; Edit(value, configure); AssetDatabase.CreateAsset(value, path); }
            else Edit(value, configure);
            return value;
        }
        private static void Append(Object value, string field, params Object[] entries) => Edit(value, data =>
        {
            var rows = Field(data, field);
            foreach (var entry in entries)
            {
                bool found = false; for (int i = 0; i < rows.arraySize; i++) if (rows.GetArrayElementAtIndex(i).objectReferenceValue == entry) { found = true; break; }
                if (!found) { int index = rows.arraySize++; rows.GetArrayElementAtIndex(index).objectReferenceValue = entry; }
            }
        });
    }
}
