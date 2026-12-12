using System;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static class CapitalSupplyContentAuthoring
    {
        private const string Root = "Assets/Settings/World/SandboxContent";
        private const string Folder = Root + "/Campaign";

        public static void Configure()
        {
            // This newly authored field previously used the same implicit primary key.
            foreach (string guid in AssetDatabase.FindAssets("t:FortRecruitmentProfileSO", new[] { Root }))
            {
                var profile = Load<FortRecruitmentProfileSO>(AssetDatabase.GUIDToAssetPath(guid));
                Edit(profile, s => { var id = Field(s, "id"); if (string.IsNullOrEmpty(id.stringValue)) id.stringValue = "default"; });
            }
            var catalog = Load<WorldContentCatalogSO>(Root + "/WorldCatalog.asset");
            using (var settings = new SerializedObject(catalog))
                if (!Field(settings, "campaignScenario").objectReferenceValue) CampaignContentAuthoring.Configure();
            var scenario = Load<CampaignScenarioSO>(Folder + "/Campaign scenario.asset");
            using (var settings = new SerializedObject(catalog))
                if (Field(settings, "campaignScenario").objectReferenceValue != scenario)
                    throw new InvalidOperationException("Capital supply authoring requires the default campaign; custom scenario was preserved.");
            var basicSource = Load<RaidSourceSO>(Folder + "/Capital source.asset");
            using var sourceSettings = new SerializedObject(basicSource);
            var raidRoute = Field(sourceSettings, "route").objectReferenceValue as RaidRouteSO;
            if (!raidRoute) throw new InvalidOperationException("Capital source has no raid route.");
            using var routeSettings = new SerializedObject(raidRoute);
            var capital = Field(routeSettings, "origin").objectReferenceValue as FortressSiteSO;
            var raidParty = Field(routeSettings, "party").objectReferenceValue as TravelPartySO;
            if (!capital || !raidParty) throw new InvalidOperationException("Capital raid route needs origin and party.");
            var support = Load<FortressSiteSO>(Folder + "/Supply fortress.asset");
            using var catalogSettings = new SerializedObject(catalog);
            var items = Field(catalogSettings, "items");
            var basicWeapon = Item(items, "equipment-item:weapon:longsword");
            var eliteWeapon = Item(items, "equipment-item:weapon:heavy-matchlock");
            var siegeWeapon = Item(items, "equipment-item:weapon:siege-arbalest");
            using var capitalSettings = new SerializedObject(capital);
            var ration = Field(capitalSettings, "rationItem").objectReferenceValue as WorldItemSO;
            if (!ration || !Contains(items, ration)) throw new InvalidOperationException("Capital ration must be registered.");
            var garrison = Field(capitalSettings, "garrisonProfile").objectReferenceValue as GarrisonProfileSO;
            if (!garrison) throw new InvalidOperationException("Capital requires its existing garrison profile.");
            using var garrisonSettings = new SerializedObject(garrison);
            var units = Field(garrisonSettings, "units");
            if (units.arraySize == 0) throw new InvalidOperationException("Capital requires an existing staffed garrison post.");
            string post = units.GetArrayElementAtIndex(0).FindPropertyRelative("postEntryId").stringValue;
            var basic = Recruitment("Capital basic recruitment", "default", basicWeapon, post, 6, 600);
            Edit(basic, s => Field(s, "id").stringValue = "default"); // Retain the pre-existing primary program identity.
            var elite = Recruitment("Capital elite recruitment", "elite", eliteWeapon, post, 4, 900);
            var siege = Recruitment("Capital siege recruitment", "siege", siegeWeapon, post, 2, 1200);
            foreach (var profile in new[] { basic, elite, siege })
                Edit(profile, s => Field(s, "equipmentCapacity").intValue = 25);
            Attach(capital, "recruitmentProfile", basic);
            Append(capital, "recruitmentProfiles", elite, siege);
            Edit(garrison, s =>
            {
                var rows = Field(s, "units");
                for (int i = 0; i < rows.arraySize; i++)
                {
                    var link = rows.GetArrayElementAtIndex(i).FindPropertyRelative("recruitment");
                    if (link.objectReferenceValue && link.objectReferenceValue != basic)
                        throw new InvalidOperationException("Custom capital garrison recruitment was preserved.");
                    link.objectReferenceValue = basic;
                    rows.GetArrayElementAtIndex(i).FindPropertyRelative("equipmentCapacity").intValue = 25;
                }
            });
            var economy = Asset<FortEconomyProfileSO>("Capital economy", s =>
            {
                Field(s, "capacity").intValue = 128;
                var rows = Field(s, "production"); rows.arraySize = 5;
                Production(rows, 0, "food", ration, 2, 120, 32);
                Production(rows, 1, "basic-weapons", basicWeapon, 1, 300, 8);
                Manpower(rows, 2, "basic-manpower", basic);
                Manpower(rows, 3, "elite-manpower", elite);
                Manpower(rows, 4, "siege-manpower", siege);
            });
            Attach(capital, "economyProfile", economy);
            var supportEconomy = Asset<FortEconomyProfileSO>("Supply economy", s =>
            {
                Field(s, "capacity").intValue = 64;
                var rows = Field(s, "production"); rows.arraySize = 2;
                Production(rows, 0, "elite-weapons", eliteWeapon, 1, 600, 8);
                Production(rows, 1, "siege-weapons", siegeWeapon, 1, 900, 4);
            });
            Attach(support, "economyProfile", supportEconomy);
            var convoy = Asset<TravelPartySO>("Supply convoy", s =>
            {
                using var template = new SerializedObject(raidParty);
                Field(s, "id").stringValue = "party:campaign-supply";
                Field(s, "label").stringValue = "보급대";
                Field(s, "faction").objectReferenceValue = Field(template, "faction").objectReferenceValue;
                Field(s, "profile").objectReferenceValue = Field(template, "profile").objectReferenceValue;
                Field(s, "playerControlled").boolValue = false;
            });
            Append(catalog, "travelParties", convoy);
            ConnectConvoyEncounters(catalog, raidParty, convoy);
            var eliteSupply = Supply("Elite supply route", "supply:capital-elite", capital, convoy, eliteWeapon);
            var siegeSupply = Supply("Siege supply route", "supply:capital-siege", capital, convoy, siegeWeapon);
            Append(support, "supplyRoutes", eliteSupply, siegeSupply);
            Attach(basicSource, "recruitment", basic);
            var eliteSource = Source("Capital elite source", "raid-source:capital-elite", basicSource, elite, 240);
            var siegeSource = Source("Capital siege source", "raid-source:capital-siege", basicSource, siege, 360);
            Append(scenario, "sources", eliteSource, siegeSource);
            AssetDatabase.SaveAssets();
            string publicationError = null;
            void ObservePublication(string message, string trace, LogType kind) { if (kind == LogType.Error || kind == LogType.Exception || kind == LogType.Assert) publicationError = message; }
            Application.logMessageReceived += ObservePublication;
            try
            {
                if (!EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"))
                    throw new InvalidOperationException("Published identity append command unavailable.");
                if (publicationError != null) throw new InvalidOperationException(publicationError);
            }
            finally { Application.logMessageReceived -= ObservePublication; }
            var world = catalog.CreateNewGame(12, 9,
                new DungeonStory.World.Spatial.CellData(DungeonStory.World.Spatial.TerrainKind.Ground,
                    DungeonStory.World.Spatial.CellArea.Interior), seed: 111);
            if (world.Campaign.Region == null) throw new InvalidOperationException("Missing authored campaign region.");
            Debug.Log("CAPITAL_SUPPLY_AUTHORING: connected basic/elite/siege training, production and physical supply routes.");
        }

        private static void ConnectConvoyEncounters(WorldContentCatalogSO catalog, TravelPartySO raidParty, TravelPartySO convoy)
        {
            using var catalogSettings = new SerializedObject(catalog);
            var encounters = Field(catalogSettings, "encounters").objectReferenceValue as EncounterSettingsSO;
            if (!encounters) throw new InvalidOperationException("Supply convoy requires the existing encounter settings.");
            using var settings = new SerializedObject(encounters);
            var rows = Field(settings, "policies");
            EncounterPartyPolicySO template = null;
            for (int i = 0; i < rows.arraySize; i++)
            {
                var policy = rows.GetArrayElementAtIndex(i).objectReferenceValue as EncounterPartyPolicySO;
                if (!policy) throw new InvalidOperationException("Missing encounter party policy at " + i);
                using var policySettings = new SerializedObject(policy);
                var party = Field(policySettings, "party").objectReferenceValue;
                if (party == convoy) return;
                if (party == raidParty) template = policy;
            }
            if (!template) throw new InvalidOperationException("Raid party has no encounter policy to share with the supply convoy.");
            var convoyPolicy = Asset<EncounterPartyPolicySO>("Supply convoy encounter policy", s =>
            {
                EditorUtility.CopySerialized(template, s.targetObject);
                s.Update();
                Field(s, "party").objectReferenceValue = convoy;
                s.targetObject.name = "Supply convoy encounter policy";
            });
            Attach(convoyPolicy, "party", convoy);
            Append(encounters, "policies", convoyPolicy);
        }

        private static FortRecruitmentProfileSO Recruitment(string name, string id, WorldItemSO weapon, string post, int target, float seconds) =>
            Asset<FortRecruitmentProfileSO>(name, s =>
            {
                Field(s, "id").stringValue = id;
                Field(s, "postEntryId").stringValue = post;
                Field(s, "weapon").objectReferenceValue = weapon;
                Field(s, "initialWeapons").intValue = 2;
                Field(s, "manpower").intValue = 8;
                Field(s, "foodPerRecruit").intValue = 2;
                Field(s, "trainingSeconds").floatValue = seconds;
                Field(s, "targetGarrison").intValue = target;
            });

        private static FortSupplyRouteSO Supply(string name, string id, FortressSiteSO destination, TravelPartySO party, WorldItemSO item) =>
            Asset<FortSupplyRouteSO>(name, s =>
            {
                Field(s, "id").stringValue = id;
                Field(s, "destination").objectReferenceValue = destination;
                Field(s, "party").objectReferenceValue = party;
                Field(s, "item").objectReferenceValue = item;
                Field(s, "units").intValue = 2;
                Field(s, "interval").doubleValue = 300;
            });

        private static RaidSourceSO Source(string name, string id, RaidSourceSO template, FortRecruitmentProfileSO recruitment, double delay) =>
            Asset<RaidSourceSO>(name, s =>
            {
                EditorUtility.CopySerialized(template, s.targetObject);
                s.Update();
                Field(s, "id").stringValue = id;
                Field(s, "recruitment").objectReferenceValue = recruitment;
                Field(s, "initialDelay").doubleValue = delay;
                Field(s, "retainedGuards").intValue = 0;
                s.targetObject.name = name;
            });

        private static void Production(SerializedProperty rows, int index, string id, WorldItemSO item, int count, double seconds, int target)
        {
            var row = rows.GetArrayElementAtIndex(index);
            row.FindPropertyRelative("id").stringValue = id;
            row.FindPropertyRelative("seconds").doubleValue = seconds;
            row.FindPropertyRelative("target").intValue = target;
            row.FindPropertyRelative("inputs").arraySize = 0;
            var outputs = row.FindPropertyRelative("outputs"); outputs.arraySize = 1;
            outputs.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = item;
            outputs.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = count;
            row.FindPropertyRelative("recruitment").objectReferenceValue = null;
            row.FindPropertyRelative("manpower").intValue = 0;
        }

        private static void Manpower(SerializedProperty rows, int index, string id, FortRecruitmentProfileSO profile)
        {
            var row = rows.GetArrayElementAtIndex(index);
            row.FindPropertyRelative("id").stringValue = id;
            row.FindPropertyRelative("seconds").doubleValue = 240;
            row.FindPropertyRelative("target").intValue = 8;
            row.FindPropertyRelative("inputs").arraySize = 0;
            row.FindPropertyRelative("outputs").arraySize = 0;
            row.FindPropertyRelative("recruitment").objectReferenceValue = profile;
            row.FindPropertyRelative("manpower").intValue = 1;
        }

        private static WorldItemSO Item(SerializedProperty items, string id)
        {
            for (int i = 0; i < items.arraySize; i++)
                if (items.GetArrayElementAtIndex(i).objectReferenceValue is WorldItemSO item && item.Id == id) return item;
            throw new InvalidOperationException("Missing registered physical weapon " + id);
        }

        private static void Attach(Object owner, string field, Object value) => Edit(owner, s =>
        {
            var link = Field(s, field);
            if (link.objectReferenceValue && link.objectReferenceValue != value)
                throw new InvalidOperationException("Custom connection preserved: " + owner.name + "." + field);
            link.objectReferenceValue = value;
        });

        private static void Append(Object owner, string field, params Object[] values) => Edit(owner, s =>
        {
            var rows = Field(s, field);
            foreach (var value in values)
            {
                if (Contains(rows, value)) continue;
                int index = rows.arraySize++; rows.GetArrayElementAtIndex(index).objectReferenceValue = value;
            }
        });

        private static bool Contains(SerializedProperty rows, Object value)
        {
            for (int i = 0; i < rows.arraySize; i++) if (rows.GetArrayElementAtIndex(i).objectReferenceValue == value) return true;
            return false;
        }

        private static T Asset<T>(string name, Action<SerializedObject> configure) where T : ScriptableObject
        {
            string path = Folder + "/" + name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing) return existing;
            if (AssetDatabase.LoadMainAssetAtPath(path)) throw new InvalidOperationException("Unexpected asset type at " + path);
            var asset = ScriptableObject.CreateInstance<T>(); asset.name = name;
            Edit(asset, configure); AssetDatabase.CreateAsset(asset, path); return asset;
        }

        private static T Load<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path)
            ?? throw new InvalidOperationException("Missing authored asset " + path);
        private static SerializedProperty Field(SerializedObject settings, string field) => settings.FindProperty(field)
            ?? throw new InvalidOperationException("Missing field " + settings.targetObject.name + "." + field);
        private static void Edit(Object owner, Action<SerializedObject> configure)
        {
            using var settings = new SerializedObject(owner); configure(settings);
            if (settings.ApplyModifiedPropertiesWithoutUndo()) EditorUtility.SetDirty(owner);
        }
    }
}
