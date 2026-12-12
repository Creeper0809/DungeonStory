using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static class CampaignContentAuthoring
    {
        private const string Root = "Assets/Settings/World/SandboxContent";
        private const string Folder = Root + "/Campaign";

        public static void Configure()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(Root + "/WorldCatalog.asset")
                ?? throw new InvalidOperationException("Missing world content catalog.");
            using var catalogSettings = new SerializedObject(catalog);
            var configuredScenario = Required(catalogSettings, "campaignScenario").objectReferenceValue;
            if (configuredScenario && AssetDatabase.GetAssetPath(configuredScenario) != Folder + "/Campaign scenario.asset")
                throw new InvalidOperationException("The catalog already uses a different campaign scenario; its connection was preserved.");
            var map = Required(catalogSettings, "worldMapGeneration").objectReferenceValue as WorldMapGenerationSO;
            var route = Required(catalogSettings, "raidRoute").objectReferenceValue as RaidRouteSO;
            if (!map || !route) throw new InvalidOperationException("Campaign authoring requires the registered world map and raid route.");
            var items = new HashSet<WorldItemSO>(ReadReferences<WorldItemSO>(catalogSettings, "items"));
            var parties = ReadReferences<TravelPartySO>(catalogSettings, "travelParties");
            var invaders = ReadReferences<InvaderBlueprintSO>(catalogSettings, "invaders");
            var objectives = ReadReferences<RaidObjectiveSO>(catalogSettings, "raidObjectives");
            if (parties.Length == 0 || invaders.Length == 0 || objectives.Length == 0)
                throw new InvalidOperationException("Campaign authoring requires registered travel parties, invaders and raid objectives.");
            var partyIds = UniqueIds(parties.Select(p => p.Id), "travel party");
            var invaderIds = UniqueIds(invaders.Select(p => p.Id), "invader");
            var objectiveIds = UniqueIds(objectives.Select(p => p.Id), "raid objective");
            CampaignContentCompiler.CompileTravelParties(parties);

            using var routeSettings = new SerializedObject(route);
            var party = Required(routeSettings, "party").objectReferenceValue as TravelPartySO;
            var barracks = Required(routeSettings, "origin").objectReferenceValue as FortressSiteSO;
            if (!party || !parties.Contains(party) || !barracks)
                throw new InvalidOperationException("The existing raid route needs a registered party and fortress origin.");
            if (CampaignContentCompiler.CompileTravelParties(new[] { party })[0].PlayerControlled)
                throw new InvalidOperationException("Campaign raid routes require a non-player travel party.");
            var placements = ReadPlacements(map, out var capital, out var minimum, out var maximum, barracks);
            if (barracks == capital || !placements.Contains(barracks))
                throw new InvalidOperationException("The existing raid route must originate from a non-primary fortress on its world map.");
            var invader = invaders[0];
            using var invaderSettings = new SerializedObject(invader);
            var equipment = ReadReferences<WorldItemSO>(invaderSettings, "equipment");
            foreach (var item in equipment)
                if (!items.Contains(item)) throw new InvalidOperationException("Unregistered garrison equipment on " + invader.name + ": " + item.name);
            var objective = objectives.OfType<CoreSiegeObjectiveSO>().FirstOrDefault()
                ?? throw new InvalidOperationException("Campaign authoring requires a registered dungeon-core siege objective.");
            var barracksPosts = ReadPostKeys(barracks, items);
            var capitalPosts = ReadPostKeys(capital, items);

            EnsureFolder(Folder);
            var created = new List<string>();
            var barracksGarrison = Profile("Barracks garrison", barracksPosts, equipment, created);
            var capitalGarrison = Profile("Capital garrison", capitalPosts, equipment, created);
            AttachGarrison(barracks, barracksGarrison);
            var training = Asset<FortRecruitmentProfileSO>("Barracks recruitment", settings =>
            {
                Required(settings, "postEntryId").stringValue = barracksPosts[0];
                Required(settings, "weapon").objectReferenceValue = equipment[0];
                Required(settings, "initialWeapons").intValue = 4;
                Required(settings, "manpower").intValue = 8;
                Required(settings, "foodPerRecruit").intValue = 2;
                Required(settings, "trainingSeconds").doubleValue = 600;
                Required(settings, "targetGarrison").intValue = 8;
            }, created);
            Edit(barracks, settings => Required(settings, "recruitmentProfile").objectReferenceValue = training);
            AttachGarrison(capital, capitalGarrison);
            var supply = SupplyFortress(barracks, barracksGarrison, created);
            AddSupplyPlacement(map, supply, minimum, maximum);
            var capitalRoute = Asset<RaidRouteSO>("Capital raid route", s =>
            {
                Required(s, "party").objectReferenceValue = party;
                Required(s, "origin").objectReferenceValue = capital;
            }, created);
            var barracksSource = Source("Barracks source", "raid-source:barracks", route, invader, objective, 60, created);
            var capitalSource = Source("Capital source", "raid-source:capital", capitalRoute, invader, objective, 90, created);
            var support = Asset<RaidPreparationSupportSO>("Supply support", s =>
            {
                Required(s, "site").objectReferenceValue = supply;
                References(Required(s, "targets"), barracksSource, capitalSource);
                Required(s, "contribution").doubleValue = .5;
            }, created);
            var goal = Asset<CampaignGoalSO>("Capital goal", s => Required(s, "site").objectReferenceValue = capital, created);
            var scenario = Asset<CampaignScenarioSO>("Campaign scenario", s =>
            {
                Required(s, "map").objectReferenceValue = map;
                References(Required(s, "sources"), barracksSource, capitalSource);
                References(Required(s, "effects"), support);
                References(Required(s, "goals"), goal);
            }, created);

            var pacing=Asset<RaidPacingSO>("Raid pacing",s=>{},created);
            var scenarioSettings=new SerializedObject(scenario);
            var pacingField=Required(scenarioSettings,"pacing");
            if(!pacingField.objectReferenceValue)
            {
                pacingField.objectReferenceValue=pacing;
                if(scenarioSettings.ApplyModifiedPropertiesWithoutUndo())EditorUtility.SetDirty(scenario);
            }

            CampaignContentCompiler.CompileWorldMap(map, items.Contains, out _);
            var compiled = CampaignContentCompiler.CompileCampaign(scenario, map, partyIds.Contains, invaderIds.Contains, objectiveIds.Contains);
            var link = Required(catalogSettings, "campaignScenario");
            if (link.objectReferenceValue && link.objectReferenceValue != scenario)
                throw new InvalidOperationException("The catalog already uses a different campaign scenario; its connection was preserved.");
            link.objectReferenceValue = scenario;
            if (catalogSettings.ApplyModifiedPropertiesWithoutUndo()) EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            if (!EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"))
                throw new InvalidOperationException("The published content identity append command is unavailable.");
            Debug.Log("CAMPAIGN_AUTHORING: created " + created.Count + " assets [" + string.Join(", ", created) +
                "]; connected " + compiled.Sources.Count + " raid sources, supply fortress " + supply.Id +
                " and primary goal " + capital.Id + ". Existing fortress layouts and primary placement were preserved.");
        }

        private static HashSet<FortressSiteSO> ReadPlacements(WorldMapGenerationSO map, out FortressSiteSO primary,
            out int minimum, out int maximum, FortressSiteSO barracks)
        {
            primary = null;
            minimum = maximum = 0;
            var sites = new HashSet<FortressSiteSO>();
            using var settings = new SerializedObject(map);
            var rows = Required(settings, "placements");
            for (int i = 0; i < rows.arraySize; i++)
            {
                var row = rows.GetArrayElementAtIndex(i);
                var fort = row.FindPropertyRelative("site").objectReferenceValue as FortressSiteSO;
                if (!fort || !sites.Add(fort)) throw new InvalidOperationException("Missing or duplicate fortress placement on " + map.name);
                if (row.FindPropertyRelative("primaryObjective").boolValue)
                {
                    if (primary) throw new InvalidOperationException("The campaign map has multiple primary objectives.");
                    primary = fort;
                }
                if (fort == barracks)
                {
                    minimum = row.FindPropertyRelative("minDistance").intValue;
                    maximum = row.FindPropertyRelative("maxDistance").intValue;
                }
            }
            if (!primary) throw new InvalidOperationException("The campaign map has no primary fortress objective.");
            return sites;
        }

        private static string[] ReadPostKeys(FortressSiteSO fort, HashSet<WorldItemSO> knownItems)
        {
            var definition = CampaignContentCompiler.CompileFort(fort, knownItems.Contains);
            using var settings = new SerializedObject(fort);
            var entrances = Required(settings, "entrances");
            var staffed = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < entrances.arraySize; i++)
            {
                var entry = entrances.GetArrayElementAtIndex(i);
                if (entry.FindPropertyRelative("guardStrength").floatValue > 0)
                    staffed.Add(entry.FindPropertyRelative("id").stringValue);
            }
            var keys = definition.GuardPosts.Count > 0
                ? definition.GuardPosts.Select(p => p.EntryId).ToArray()
                : definition.Entrances.Where(e => staffed.Contains(e.Id)).Select(e => e.Id).ToArray();
            if (keys.Length == 0) throw new InvalidOperationException("The fortress has no staffed post for its campaign garrison: " + fort.name);
            return keys;
        }

        private static GarrisonProfileSO Profile(string name, string[] posts, WorldItemSO[] equipment, List<string> created) =>
            Asset<GarrisonProfileSO>(name, settings =>
            {
                int rows = Math.Min(posts.Length, 4);
                var units = Required(settings, "units");
                units.arraySize = rows;
                for (int i = 0; i < rows; i++)
                {
                    var unit = units.GetArrayElementAtIndex(i);
                    unit.FindPropertyRelative("id").stringValue = "unit:" + posts[i];
                    unit.FindPropertyRelative("postEntryId").stringValue = posts[i];
                    unit.FindPropertyRelative("count").intValue = 4 / rows + (i < 4 % rows ? 1 : 0);
                    References(unit.FindPropertyRelative("equipment"), equipment);
                }
            }, created);

        private static void AttachGarrison(FortressSiteSO fort, GarrisonProfileSO profile)
        {
            Edit(fort, settings =>
            {
                var link = Required(settings, "garrisonProfile");
                if (link.objectReferenceValue && link.objectReferenceValue != profile)
                    throw new InvalidOperationException("The fortress already has another garrison profile: " + fort.name);
                link.objectReferenceValue = profile;
            });
        }

        private static FortressSiteSO SupplyFortress(FortressSiteSO template, GarrisonProfileSO profile, List<string> created)
        {
            string path = Folder + "/Supply fortress.asset";
            var existing = AssetDatabase.LoadAssetAtPath<FortressSiteSO>(path);
            if (existing) return existing;
            if (AssetDatabase.LoadMainAssetAtPath(path)) throw new InvalidOperationException("Unexpected asset type at " + path);
            var fort = Object.Instantiate(template);
            fort.name = "Supply fortress";
            Edit(fort, settings =>
            {
                Required(settings, "id").stringValue = "fort:campaign-supply";
                Required(settings, "label").stringValue = "보급 요새";
                Required(settings, "attackTarget").boolValue = true;
                Required(settings, "allowsCaravanOrigin").boolValue = true;
                Required(settings, "allowsPatronHome").boolValue = false;
                Required(settings, "recruitmentProfile").objectReferenceValue = null;
                Required(settings, "garrisonProfile").objectReferenceValue = profile;
            });
            AssetDatabase.CreateAsset(fort, path);
            created.Add(path);
            return fort;
        }

        private static void AddSupplyPlacement(WorldMapGenerationSO map, FortressSiteSO supply, int minimum, int maximum)
        {
            Edit(map, settings =>
            {
                var rows = Required(settings, "placements");
                for (int i = 0; i < rows.arraySize; i++)
                {
                    var row = rows.GetArrayElementAtIndex(i);
                    if (row.FindPropertyRelative("site").objectReferenceValue != supply) continue;
                    if (row.FindPropertyRelative("primaryObjective").boolValue)
                        throw new InvalidOperationException("The authored supply fortress cannot replace the existing primary objective.");
                    return;
                }
                int index = rows.arraySize;
                rows.arraySize++;
                var appended = rows.GetArrayElementAtIndex(index);
                appended.FindPropertyRelative("site").objectReferenceValue = supply;
                appended.FindPropertyRelative("minDistance").intValue = minimum;
                appended.FindPropertyRelative("maxDistance").intValue = maximum;
                appended.FindPropertyRelative("primaryObjective").boolValue = false;
            });
        }

        private static RaidSourceSO Source(string name, string id, RaidRouteSO route, InvaderBlueprintSO invader,
            RaidObjectiveSO objective, double preparation, List<string> created) => Asset<RaidSourceSO>(name, settings =>
        {
            Required(settings, "id").stringValue = id;
            Required(settings, "route").objectReferenceValue = route;
            Required(settings, "invader").objectReferenceValue = invader;
            Required(settings, "objective").objectReferenceValue = objective;
            Required(settings, "entry").vector2IntValue = Vector2Int.zero;
            Required(settings, "count").intValue = 2;
            Required(settings, "preparationWork").doubleValue = preparation;
            Required(settings, "admissionInterval").doubleValue = 1;
            Required(settings, "initialDelay").doubleValue = 120;
            Required(settings, "repeatInterval").doubleValue = 300;
            Required(settings, "retryInterval").doubleValue = 2;
            Required(settings, "basePreparationRate").doubleValue = .5;
            Required(settings, "maximumPreparationRate").doubleValue = 1;
        }, created);

        private static T[] ReadReferences<T>(SerializedObject settings, string field) where T : Object
        {
            var rows = Required(settings, field);
            var result = new T[rows.arraySize];
            for (int i = 0; i < result.Length; i++)
            {
                result[i] = rows.GetArrayElementAtIndex(i).objectReferenceValue as T;
                if (!result[i]) throw new InvalidOperationException("Missing or invalid reference at " + settings.targetObject.name + "." + field + "[" + i + "]");
            }
            return result;
        }

        private static HashSet<string> UniqueIds(IEnumerable<string> values, string kind)
        {
            var result = new HashSet<string>(StringComparer.Ordinal);
            foreach (var id in values)
                if (!result.Add(id)) throw new InvalidOperationException("Duplicate registered " + kind + " ID: " + id);
            return result;
        }

        private static T Asset<T>(string name, Action<SerializedObject> configure, List<string> created) where T : ScriptableObject
        {
            string path = Folder + "/" + name + ".asset";
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing) return existing;
            if (AssetDatabase.LoadMainAssetAtPath(path)) throw new InvalidOperationException("Unexpected asset type at " + path);
            var asset = ScriptableObject.CreateInstance<T>();
            asset.name = name;
            Edit(asset, configure);
            AssetDatabase.CreateAsset(asset, path);
            created.Add(path);
            return asset;
        }

        private static void Edit(Object asset, Action<SerializedObject> configure)
        {
            using var settings = new SerializedObject(asset);
            configure(settings);
            if (settings.ApplyModifiedPropertiesWithoutUndo()) EditorUtility.SetDirty(asset);
        }

        private static SerializedProperty Required(SerializedObject settings, string field) => settings.FindProperty(field)
            ?? throw new InvalidOperationException("Missing authored field " + settings.targetObject.name + "." + field);

        private static void References(SerializedProperty list, params Object[] values)
        {
            list.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int split = path.LastIndexOf('/');
            EnsureFolder(path.Substring(0, split));
            AssetDatabase.CreateFolder(path.Substring(0, split), path.Substring(split + 1));
        }
    }
}
