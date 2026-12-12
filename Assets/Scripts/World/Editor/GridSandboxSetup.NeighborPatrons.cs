using System;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxSetup
    {
        private const string NeighborPatronFolder = WorldContentAssetSetup.Folder + "/NeighborPatrons";

        public static void SetupNeighborPatronsForBatch()
        {
            if (!Application.isBatchMode)
                throw new InvalidOperationException("Neighbor patron setup requires an isolated batch Editor.");
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(WorldContentAssetSetup.Folder + "/WorldCatalog.asset")
                ?? throw new InvalidOperationException("Missing sandbox world catalog.");
            using var catalogData = new SerializedObject(catalog);
            var map = catalogData.FindProperty("worldMapGeneration").objectReferenceValue as WorldMapGenerationSO
                ?? throw new InvalidOperationException("Sandbox catalog has no world map generation definition.");
            var patronage = catalogData.FindProperty("patronage").objectReferenceValue as PatronageSettingsSO
                ?? throw new InvalidOperationException("Sandbox catalog has no patronage settings.");
            using var mapData = new SerializedObject(map);
            if (mapData.FindProperty("settlementPlacements").arraySize != 0)
                throw new InvalidOperationException("Migrate legacy world site placements before authoring patron routes.");
            if (mapData.FindProperty("radius").intValue < 5)
                throw new InvalidOperationException("Neighbor settlement distances 2..5 require a world map radius of at least 5.");
            if (!AssetDatabase.IsValidFolder(NeighborPatronFolder))
                AssetDatabase.CreateFolder(WorldContentAssetSetup.Folder, "NeighborPatrons");

            var faction = FindNeighborMonsterFaction() ?? NeighborAsset<CampaignFactionSO>("Monster faction", "faction:neighbor-monsters", data =>
            {
                data.FindProperty("label").stringValue = "이웃 몬스터 세력";
            });
            var country = NeighborAsset<WorldCountrySO>("Monster country", "country:neighbor-monsters", data =>
            {
                data.FindProperty("label").stringValue = "몬스터 연맹";
                data.FindProperty("faction").objectReferenceValue = faction;
                data.FindProperty("tint").colorValue = new Color32(128, 91, 165, 255);
            });
            var profile = NeighborAsset<TravelProfileSO>("Patron walking", "travel-profile:neighbor-patrons", data =>
            {
                data.FindProperty("speed").floatValue = 1;
                data.FindProperty("canAssist").boolValue = false;
                data.FindProperty("escortBurden").floatValue = .25f;
            });
            using var patronageData = new SerializedObject(patronage);
            var encounters = catalogData.FindProperty("encounters").objectReferenceValue as EncounterSettingsSO
                ?? throw new InvalidOperationException("Missing encounter settings for patron parties.");
            using var encounterData = new SerializedObject(encounters);
            var sight = AssetDatabase.LoadAssetAtPath<EncounterVisibilitySO>(WorldContentAssetSetup.Folder + "/Travel/NearbySight.asset")
                ?? throw new InvalidOperationException("Missing reusable travel sight policy.");
            var pass = AssetDatabase.LoadAssetAtPath<EncounterRuleSO>(WorldContentAssetSetup.Folder + "/Travel/PassRule.asset")
                ?? throw new InvalidOperationException("Missing reusable pass encounter rule.");
            for (int i = 0; i < 2; i++)
            {
                bool cavern = i == 0;
                string key = cavern ? "moon-cavern" : "ember-burrow";
                string title = cavern ? "달빛 동굴 마을" : "잿불 굴 마을";
                var settlement = NeighborAsset<WorldSettlementSO>(cavern ? "Moon cavern settlement" : "Ember burrow settlement", "settlement:" + key, data =>
                {
                    data.FindProperty("label").stringValue = title;
                    data.FindProperty("country").objectReferenceValue = country;
                }, data =>
                {
                    data.FindProperty("attackTarget").boolValue = false;
                    data.FindProperty("allowsCaravanOrigin").boolValue = false;
                    data.FindProperty("allowsPatronHome").boolValue = true;
                });
                var origin = NeighborAsset<DungeonOriginSO>(cavern ? "Moon cavern patron origin" : "Ember burrow patron origin", "dungeon:neighbor-" + key, _ => { });
                var party = NeighborAsset<TravelPartySO>(cavern ? "Moon cavern customers" : "Ember burrow customers", "party:patrons-" + key, data =>
                {
                    data.FindProperty("label").stringValue = title + " 손님";
                    data.FindProperty("faction").objectReferenceValue = faction;
                    data.FindProperty("profile").objectReferenceValue = profile;
                    data.FindProperty("playerControlled").boolValue = false;
                });
                var route = NeighborAsset<PatronRouteSO>(cavern ? "Moon cavern patron route" : "Ember burrow patron route", "patron-route:" + key, data =>
                {
                    data.FindProperty("label").stringValue = title + " 방문길";
                    data.FindProperty("settlement").objectReferenceValue = settlement;
                    data.FindProperty("origin").objectReferenceValue = origin;
                    data.FindProperty("party").objectReferenceValue = party;
                    data.FindProperty("interval").floatValue = cavern ? 90 : 130;
                    data.FindProperty("partySize").intValue = cavern ? 1 : 2;
                    data.FindProperty("wallet").intValue = 100;
                    data.FindProperty("maxItems").intValue = 1;
                    data.FindProperty("maxActiveParties").intValue = 1;
                    data.FindProperty("admissionWaitSeconds").floatValue = 30;
                });
                var policy = NeighborAsset<EncounterPartyPolicySO>(cavern ? "Moon cavern patron policy" : "Ember burrow patron policy", null, data =>
                {
                    data.FindProperty("party").objectReferenceValue = party;
                    data.FindProperty("visibility").objectReferenceValue = sight;
                    var rules = data.FindProperty("rules"); rules.arraySize = 1;
                    rules.GetArrayElementAtIndex(0).objectReferenceValue = pass;
                });
                AppendNeighborReference(encounterData.FindProperty("policies"), policy);
                AppendNeighborReference(catalogData.FindProperty("travelParties"), party);
                AppendNeighborReference(catalogData.FindProperty("dungeonOrigins"), origin);
                AppendNeighborReference(patronageData.FindProperty("origins"), origin);
                AppendNeighborReference(mapData.FindProperty("patronRoutes"), route);
                var placements = mapData.FindProperty("placements");
                int placementIndex = -1;
                for (int j = 0; j < placements.arraySize; j++)
                    if (placements.GetArrayElementAtIndex(j).FindPropertyRelative("site").objectReferenceValue == settlement)
                    {
                        if (placementIndex >= 0) throw new InvalidOperationException("Duplicate existing neighbor settlement placement: " + settlement.Id);
                        placementIndex = j;
                    }
                if (placementIndex < 0) { placementIndex = placements.arraySize; placements.arraySize++; }
                var placement = placements.GetArrayElementAtIndex(placementIndex);
                placement.FindPropertyRelative("site").objectReferenceValue = settlement;
                placement.FindPropertyRelative("primaryObjective").boolValue = false;
                placement.FindPropertyRelative("minDistance").intValue = 2;
                placement.FindPropertyRelative("maxDistance").intValue = 5;
            }
            SaveNeighborChanges(mapData, map);
            SaveNeighborChanges(patronageData, patronage);
            SaveNeighborChanges(catalogData, catalog);
            SaveNeighborChanges(encounterData, encounters);
            AssetDatabase.SaveAssets();
            if (!EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"))
                throw new InvalidOperationException("Could not register new neighbor patron content identities.");
            Debug.Log("NEIGHBOR_PATRON_AUTHORING=PASS Catalog=" + AssetDatabase.GetAssetPath(catalog) +
                " Map=" + AssetDatabase.GetAssetPath(map) + " Country=" + AssetDatabase.GetAssetPath(country));
        }

        private static CampaignFactionSO FindNeighborMonsterFaction()
        {
            CampaignFactionSO result = null;
            foreach (string guid in AssetDatabase.FindAssets("t:CampaignFactionSO", new[] { WorldContentAssetSetup.Folder }))
            {
                var candidate = AssetDatabase.LoadAssetAtPath<CampaignFactionSO>(AssetDatabase.GUIDToAssetPath(guid));
                using var data = new SerializedObject(candidate);
                string id = data.FindProperty("id").stringValue;
                if (id != "monster" && id != "monsters" && id != "faction:neighbor-monsters") continue;
                if (result) throw new InvalidOperationException("Multiple suitable monster campaign factions; choose one before authoring neighbor patrons.");
                result = candidate;
            }
            return result;
        }

        private static T NeighborAsset<T>(string file, string id, Action<SerializedObject> configure,
            Action<SerializedObject> configureNew = null) where T : ScriptableObject
        {
            string path = NeighborPatronFolder + "/" + file + ".asset";
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing && !(existing is T)) throw new InvalidOperationException("Unexpected neighbor content type at " + path);
            var asset = existing as T;
            bool created = !asset;
            if (created) { asset = ScriptableObject.CreateInstance<T>(); asset.name = file; }
            using var data = new SerializedObject(asset);
            var identity = data.FindProperty("id");
            if (id != null && !created && identity.stringValue != id)
                throw new InvalidOperationException("Unexpected neighbor content identity at " + path);
            if (id != null) identity.stringValue = id;
            configure(data);
            if (created) configureNew?.Invoke(data);
            data.ApplyModifiedPropertiesWithoutUndo();
            if (created) AssetDatabase.CreateAsset(asset, path);
            else EditorUtility.SetDirty(asset);
            return asset;
        }

        private static void AppendNeighborReference(SerializedProperty list, Object value)
        {
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == value) return;
            int next = list.arraySize;
            list.arraySize++;
            list.GetArrayElementAtIndex(next).objectReferenceValue = value;
        }

        private static void SaveNeighborChanges(SerializedObject data, Object asset)
        {
            if (data.ApplyModifiedPropertiesWithoutUndo()) EditorUtility.SetDirty(asset);
        }
    }
}
