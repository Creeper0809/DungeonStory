using System;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Content;
using DungeonStory.World.Encounters;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    // One-time authoring of ordinary reusable content. Existing configured assets are retained.
    public static class WorldTravelContentAuthoring
    {
        private const string Root = "Assets/Settings/World/SandboxContent/Travel";
        private const string Catalog = "Assets/Settings/World/SandboxContent/WorldCatalog.asset";
        public static void SetupForBatch()
        {
            EnsureFolder(Root);
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(Catalog) ?? throw new InvalidOperationException("Missing world catalog.");
            var player = Asset<CampaignFactionSO>("Player", s => { Text(s, "id", "dungeon"); Text(s, "label", "던전"); });
            var human = Asset<CampaignFactionSO>("Human", s => { Text(s, "id", "human"); Text(s, "label", "인간 세력"); });
            var merchant = Asset<CampaignFactionSO>("Merchant", s => { Text(s, "id", "merchant"); Text(s, "label", "상단"); });
            var walking = Asset<TravelProfileSO>("Walking", s => { Text(s, "id", "walking"); s.FindProperty("speed").floatValue = 1; });
            TravelPartySO Party(string file, string id, string label, CampaignFactionSO faction, bool controlled) => Asset<TravelPartySO>(file, s =>
            { Text(s, "id", id); Text(s, "label", label); Ref(s, "faction", faction); Ref(s, "profile", walking); s.FindProperty("playerControlled").boolValue = controlled; });
            var scouts = Party("Expedition", "expedition", "원정대", player, true);
            var raiders = Party("Raiders", "raid-march", "습격대", human, false);
            var caravans = Party("Caravans", "caravan-march", "이동 상단", merchant, false);
            var relations = Asset<CampaignRelationsSO>("Relations", s =>
            {
                var rows = s.FindProperty("relations"); rows.arraySize = 9; int i = 0;
                foreach (var observer in new[] { player, human, merchant }) foreach (var target in new[] { player, human, merchant })
                {
                    var row = rows.GetArrayElementAtIndex(i++);
                    row.FindPropertyRelative("observer").objectReferenceValue = observer;
                    row.FindPropertyRelative("target").objectReferenceValue = target;
                    row.FindPropertyRelative("disposition").enumValueIndex = (int)(observer == human ^ target == human ? FactionDisposition.Hostile : FactionDisposition.Friendly);
                }
                s.FindProperty("unspecified").enumValueIndex = (int)FactionDisposition.Neutral;
            });
            var hostile = Asset<RelationEncounterConditionSO>("Hostile", s => s.FindProperty("relation").enumValueIndex = (int)FactionDisposition.Hostile);
            var sight = Asset<DistanceEncounterVisibilitySO>("NearbySight", s => s.FindProperty("radius").intValue = 2);
            var pass = Asset<PassEncounterActionSO>("Pass", s => Text(s, "id", "pass"));
            var retreat = Asset<RetreatEncounterActionSO>("Retreat", s => Text(s, "id", "retreat"));
            var plain = Asset<FieldBattleProfileSO>("Plain", s => Text(s, "id", "plain"));
            var fight = Asset<BattleEncounterActionSO>("Fight", s => { Text(s, "id", "fight"); Ref(s, "field", plain); });
            var trade = Asset<TradeEncounterActionSO>("Trade", s => Text(s, "id", "field-trade"));
            var merchantParty = Asset<OtherPartyEncounterConditionSO>("MerchantParty", s => Ref(s, "other", caravans));
            EncounterRuleSO Rule(string file, string id, bool enemies, string automatic, params (string key, string label, EncounterActionSO action)[] options) => Asset<EncounterRuleSO>(file, s =>
            {
                Text(s, "id", id); Text(s, "automaticChoice", automatic);
                Refs(s, "conditions", enemies ? new UnityEngine.Object[] { hostile } : Array.Empty<UnityEngine.Object>());
                var rows = s.FindProperty("options"); rows.arraySize = options.Length;
                for (int i = 0; i < options.Length; i++)
                {
                    var row = rows.GetArrayElementAtIndex(i); row.FindPropertyRelative("id").stringValue = options[i].key;
                    row.FindPropertyRelative("label").stringValue = options[i].label; row.FindPropertyRelative("action").objectReferenceValue = options[i].action;
                }
            });
            var choose = Rule("PlayerHostile", "player-hostile", true, "", ("fight", "교전한다", fight), ("retreat", "출발지로 철수", retreat));
            var attack = Rule("RaiderHostile", "raider-hostile", true, "fight", ("fight", "교전한다", fight));
            var flee = Rule("MerchantHostile", "merchant-hostile", true, "retreat", ("retreat", "출발지로 철수", retreat));
            var peaceful = Rule("PassRule", "peaceful", false, "pass", ("pass", "서로 지나간다", pass));
            var tradeRule = Asset<EncounterRuleSO>("PlayerTrade", s =>
            {
                Text(s, "id", "player-trade"); Text(s, "automaticChoice", ""); Refs(s, "conditions", new UnityEngine.Object[] { merchantParty });
                var rows = s.FindProperty("options"); rows.arraySize = 2;
                var first = rows.GetArrayElementAtIndex(0); first.FindPropertyRelative("id").stringValue = "trade";
                first.FindPropertyRelative("label").stringValue = "현장에서 거래"; first.FindPropertyRelative("action").objectReferenceValue = trade;
                var next = rows.GetArrayElementAtIndex(1); next.FindPropertyRelative("id").stringValue = "pass";
                next.FindPropertyRelative("label").stringValue = "서로 지나간다"; next.FindPropertyRelative("action").objectReferenceValue = pass;
            });
            EncounterPartyPolicySO Policy(string file, TravelPartySO party, params EncounterRuleSO[] rules) => Asset<EncounterPartyPolicySO>(file, s =>
            { Ref(s, "party", party); Ref(s, "visibility", sight); Refs(s, "rules", rules); });
            var policies = new[] { Policy("PlayerPolicy", scouts, choose, peaceful), Policy("RaidPolicy", raiders, attack, peaceful), Policy("CaravanPolicy", caravans, flee, peaceful) };
            var playerPolicy = new SerializedObject(policies[0]); var rules = playerPolicy.FindProperty("rules"); bool hasTrade = false;
            for (int i = 0; i < rules.arraySize; i++) hasTrade |= rules.GetArrayElementAtIndex(i).objectReferenceValue == tradeRule;
            if (!hasTrade)
            {
                // Explicit content upgrade: insert before the permissive pass rule, after hostile handling.
                rules.InsertArrayElementAtIndex(Math.Min(1, rules.arraySize)); rules.GetArrayElementAtIndex(Math.Min(1, rules.arraySize - 1)).objectReferenceValue = tradeRule;
                playerPolicy.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(policies[0]);
            }
            var settings = Asset<EncounterSettingsSO>("Encounters", s => { Ref(s, "relations", relations); Refs(s, "policies", policies); });
            var origin = catalog.FindFortSite("fort:east-watch") ?? throw new InvalidOperationException("Missing incoming origin site.");
            var raidRoute = Asset<RaidRouteSO>("RaidRoute", s => { Ref(s, "party", raiders); Ref(s, "origin", origin); });
            var edited = new SerializedObject(catalog); var configuredCaravans = edited.FindProperty("caravans"); var routes = new List<CaravanRouteSO>();
            for (int i = 0; i < configuredCaravans.arraySize; i++)
            {
                var caravan = configuredCaravans.GetArrayElementAtIndex(i).objectReferenceValue as TradeCaravanSO;
                if (!caravan) throw new InvalidOperationException("Missing catalog caravan.");
                routes.Add(Asset<CaravanRouteSO>("CaravanRoute" + i, s =>
                { Ref(s, "party", caravans); Ref(s, "origin", origin); Ref(s, "caravan", caravan); s.FindProperty("people").intValue = 2; }));
            }
            if (edited.FindProperty("travelParties").arraySize == 0) Refs(edited, "travelParties", new[] { scouts, raiders, caravans });
            if (!edited.FindProperty("expeditionTravel").objectReferenceValue) Ref(edited, "expeditionTravel", scouts);
            if (!edited.FindProperty("encounters").objectReferenceValue) Ref(edited, "encounters", settings);
            if (edited.FindProperty("battlefieldActions").arraySize == 0) Refs(edited, "battlefieldActions", new[] { fight });
            if (edited.FindProperty("tradeActions").arraySize == 0) Refs(edited, "tradeActions", new[] { trade });
            if (!edited.FindProperty("raidRoute").objectReferenceValue) Ref(edited, "raidRoute", raidRoute);
            if (edited.FindProperty("caravanRoutes").arraySize == 0) Refs(edited, "caravanRoutes", routes.ToArray());
            edited.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(catalog);
            EnsureJourneyCare(scouts, raiders, caravans);
            AssetDatabase.SaveAssets();
            if (!EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"))
                throw new InvalidOperationException("Cannot register the newly authored content identities.");
            // Compilation follows the same public content path used by a new game.
            var world = catalog.CreateNewGame(12, 9, new DungeonStory.World.Spatial.CellData(DungeonStory.World.Spatial.TerrainKind.Ground, DungeonStory.World.Spatial.CellArea.Interior), seed: 111);
            if (world.Campaign.Region == null) throw new InvalidOperationException("Missing authored campaign region.");
            Debug.Log("WORLD_TRAVEL_AUTHORING=PASS. Existing configured assets preserved; content compiled through CreateNewGame.");
            EditorApplication.Exit(0);
        }
        private static void EnsureJourneyCare(params TravelPartySO[] parties)
        {
            const string content = "Assets/Settings/World/SandboxContent/";
            var food = AssetDatabase.LoadAssetAtPath<WorldItemSO>(content + "PreservedFood.asset");
            var water = AssetDatabase.LoadAssetAtPath<WorldItemSO>(content + "Drinking water.asset");
            var dressing = AssetDatabase.LoadAssetAtPath<WorldItemSO>(content + "Wound dressing.asset");
            var procedure = AssetDatabase.LoadAssetAtPath<SurgerySO>(content + "Dress wound.asset");
            if (!food || !water || !dressing || !procedure) throw new InvalidOperationException("Journey care requires the registered food, water and field dressing definitions.");
            var profile = Asset<JourneyCareProfileSO>("JourneyCare", settings =>
            {
                var rows = settings.FindProperty("supplies"); rows.arraySize = 4;
                var ration = AssetDatabase.LoadAssetAtPath<WorldItemSO>(content + "Ration plate.asset");
                if (!ration) throw new InvalidOperationException("Missing alternate journey food.");
                var items = new[] { food, water, dressing, ration };
                for (int i = 0; i < items.Length; i++)
                {
                    var row = rows.GetArrayElementAtIndex(i);
                    row.FindPropertyRelative("item").objectReferenceValue = items[i];
                    row.FindPropertyRelative("unitsPerPerson").intValue = i == 3 ? 0 : i == 2 ? 1 : 2;
                    row.FindPropertyRelative("procedure").objectReferenceValue = i == 2 ? procedure : null;
                }
                settings.FindProperty("automaticCamp").boolValue = true;
                settings.FindProperty("checkSeconds").doubleValue = 1;
                settings.FindProperty("personalCapacity").intValue = 25;
                settings.FindProperty("restEfficiency").doubleValue = 1;
            });
            foreach (var party in parties)
            {
                var settings = new SerializedObject(party);
                if (settings.FindProperty("care").objectReferenceValue) continue;
                Ref(settings, "care", profile); settings.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(party);
            }
        }
        private static T Asset<T>(string name, Action<SerializedObject> configure) where T : ScriptableObject
        {
            string path = Root + "/" + name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing) return existing;
            if (File.Exists(path)) throw new InvalidOperationException("Unexpected asset type at " + path);
            var value = ScriptableObject.CreateInstance<T>(); value.name = name;
            var serialized = new SerializedObject(value); configure(serialized); serialized.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(value, path); return value;
        }
        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            string parent = path.Substring(0, path.LastIndexOf('/')); EnsureFolder(parent);
            AssetDatabase.CreateFolder(parent, path.Substring(path.LastIndexOf('/') + 1));
        }
        private static void Text(SerializedObject target, string key, string value) => target.FindProperty(key).stringValue = value;
        private static void Ref(SerializedObject target, string key, UnityEngine.Object value) => target.FindProperty(key).objectReferenceValue = value;
        private static void Refs(SerializedObject target, string key, IReadOnlyList<UnityEngine.Object> values)
        {
            var array = target.FindProperty(key); array.arraySize = values.Count;
            for (int i = 0; i < values.Count; i++) array.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }
    }
}
