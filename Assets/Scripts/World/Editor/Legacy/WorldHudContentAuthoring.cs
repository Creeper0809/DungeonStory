using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEditor;

namespace DungeonStory.World.Editor
{
    internal static class WorldHudContentAuthoring
    {
        private static readonly Dictionary<string, (string label, string category)> Facilities = new()
        {
            { "demo-start-storage", ("보관 창고", "물류") },
            { "area-lamp", ("구역등", "전력") },
            { "bed", ("침대", "생활") },
            { "buffet-counter", ("뷔페 배식대", "영업") },
            { "burst-entry-trap", ("연발 입구 함정", "방어") },
            { "burst-turret", ("연발 포탑", "방어") },
            { "commons-table", ("공용 식탁", "생활") },
            { "double-bed", ("더블 침대", "생활") },
            { "drinking-tank", ("식수통", "생활") },
            { "dungeon-core", ("던전 핵", "구조") },
            { "entry-trap", ("입구 함정", "방어") },
            { "medical-bed", ("병상", "의료") },
            { "prison-workshop", ("포로 작업장", "생산") },
            { "research-bench", ("연구대", "연구") },
            { "restaurant-kitchen", ("식당 주방", "영업") },
            { "room-discharge-trap", ("방 배출 함정", "방어") },
            { "room-guard", ("방 경비 장치", "방어") },
            { "shock-plate", ("충격 발판", "방어") },
            { "shop-checkout", ("계산대", "영업") },
            { "shop-shelf", ("진열대", "영업") },
            { "smelting-kiln", ("제련로", "생산") },
            { "staffed-smelting-kiln", ("작업자 제련로", "생산") },
            { "toilet", ("화장실", "생활") },
            { "unattended-buffet", ("무인 뷔페", "영업") },
            { "washbasin", ("세면대", "생활") },
            { "watch-turret", ("감시 포탑", "방어") },
            { "wired-worklight", ("유선 작업등", "전력") },
            { "wood-generator", ("목재 발전기", "전력") },
            { "food-disposal", ("음식물 처리기", "물류") },
            { "irrigated-planter", ("관개 재배대", "생산") },
            { "mushroom-bed", ("버섯 재배대", "생산") },
            { "room-cooler", ("방 냉각기", "생활") },
            { "soil-planter", ("토양 재배대", "생산") },
            { "water-sprinkler", ("스프링클러", "방어") },
            { "wooden-fire-cabinet", ("목재 보관함", "물류") },
            { "blacksmith-workbench", ("대장장이 작업대", "생산") },
            { "tailoring-workbench", ("재봉 작업대", "생산") },
            { "quest:furnishing-bench", ("장식품 작업대", "생산") },
            { "quest:dining-table", ("장식 식탁", "생활") },
            { "trap:stone-frame", ("돌틀 함정", "방어") },
            { "trap:thermal-spray", ("열 분사 함정", "방어") },
        };
        private static readonly Dictionary<string, string> Needs = new()
        {
            { "need:excretion", "배변" }, { "need:fun", "재미" },
            { "need:hunger", "식사" }, { "need:hygiene", "위생" },
            { "need:sleep", "수면" }, { "need:thirst", "갈증" }
        };

        private static readonly Dictionary<string, string> Origins = new()
        {
            { "dungeon:moon-cavern", "달빛 동굴" },
            { "dungeon:ember-burrow", "잿불 굴" }
        };

        private static readonly Dictionary<string, string> MoodLabels = new()
        {
            { "Bored", "심심함" }, { "Severely bored", "너무 지루함" },
            { "Tired", "잠이 부족함" }, { "Exhausted", "탈진할 만큼 피곤함" },
            { "Filthy", "몸이 더러움" }, { "Wants to wash", "씻지 못함" },
            { "Needs a toilet", "배변을 참음" }, { "Urgently needs a toilet", "배변이 너무 급함" },
            { "Prolonged hunger", "오랫동안 굶음" }, { "Prolonged thirst", "오랫동안 목마름" },
            { "Curious about human meals", "인간의 식사를 구경함" },
            { "Happy with picture book dining", "그림책처럼 식사함" },
            { "Uneasy under watching eyes", "누군가 지켜봐 불안함" },
            { "Pleased with dining room", "마음에 드는 식당" }
        };

        internal static void Apply()
        {
            const string folder = "Assets/Settings/World/SandboxContent";
            int facilities = 0;
            // Load concrete assets; Unity's cached type search can omit types moved through asmrefs.
            foreach (var path in System.IO.Directory.EnumerateFiles("Assets/Settings/World", "*.asset", System.IO.SearchOption.AllDirectories))
            {
                var main = AssetDatabase.LoadMainAssetAtPath(path.Replace('\\', '/'));
                if (main is DungeonOriginSO origin && Origins.TryGetValue(origin.Id, out var originLabel))
                {
                    using var entry = new SerializedObject(origin);
                    SetEmpty(entry, "displayName", originLabel);
                    entry.ApplyModifiedPropertiesWithoutUndo();
                }
                if ((main is ResidentDistressSO || main is DungeonStory.World.Quests.Integration.ResidentMoodEffectSO) &&
                    MoodLabels.TryGetValue(main.name, out var moodLabel))
                {
                    using var mood = new SerializedObject(main);
                    SetEmpty(mood, "displayName", moodLabel);
                    mood.ApplyModifiedPropertiesWithoutUndo();
                }
                var asset = main as FacilityBlueprintSO;
                if (!asset) continue;
                if (!Facilities.TryGetValue(asset.Id, out var value)) continue;
                var serialized = new SerializedObject(asset);
                SetEmpty(serialized, "displayName", value.label);
                SetEmpty(serialized, "buildCategory", value.category);
                serialized.ApplyModifiedPropertiesWithoutUndo();
                facilities++;
            }
            foreach (var guid in AssetDatabase.FindAssets("t:ResidentNeedSO", new[] { folder }))
            {
                var asset = AssetDatabase.LoadAssetAtPath<ResidentNeedSO>(AssetDatabase.GUIDToAssetPath(guid));
                if (!Needs.TryGetValue(asset.Id, out var label)) continue;
                var serialized = new SerializedObject(asset);
                SetEmpty(serialized, "displayName", label);
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
            UnityEngine.Debug.Log("HUD content labels: " + facilities + " facilities.");
        }

        private static void SetEmpty(SerializedObject asset, string field, string value)
        {
            var property = asset.FindProperty(field);
            if (string.IsNullOrWhiteSpace(property.stringValue)) property.stringValue = value;
        }
    }
}
