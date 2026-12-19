using System;
using System.Collections.Generic;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    // Explicit demo-only authoring. Shared sources and previously issued plans are never rewritten.
    public static class AutonomousRaidAuthoring
    {
        private const string Demo = "Assets/Settings/World/Demo/";
        private const string Shared = "Assets/Settings/World/SandboxContent/";
        private const string Campaign = Shared + "Campaign/";
        private const string Root = Demo + "AutonomousRaids/";
        private const string ObjectivePath = Root + "Observe objective.asset";
        private const string PolicyPath = Root + "Autonomous raids.asset";

        private sealed class SourceInput
        {
            internal string Key;
            internal RaidSourceSO Source;
            internal FortRecruitmentProfileSO Recruitment;
            internal Object Species;
            internal Object[] Equipment;
            internal Object SourceRecruitment;
            internal int Count;
            internal string InvaderPath => Root + Key + " guard.asset";
            internal string RosterPath => Root + Key + " roster.asset";
            internal string InvaderId => "invader:demo-autonomous-" + Key;
        }

        [MenuItem("DungeonStory/Demo/Install Autonomous Raids")]
        public static void Install()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Finish Play, compilation and import before authoring autonomous raids.");
            var catalog = Need<WorldContentCatalogSO>(Demo + "DemoCatalog.asset");
            var scenario = Need<CampaignScenarioSO>(Demo + "CombatComposition/Campaign.asset");
            var template = Need<InvaderBlueprintSO>(Shared + "Scout invader.asset");
            var barracks = ReadInput("barracks", "Barracks");
            var elite = ReadInput("capital-elite", "Capital elite");
            var siege = ReadInput("capital-siege", "Capital siege");
            var inputs = new[] { barracks, elite, siege };

            // Initial Barracks guards and the Capital engineer use these exact real loadouts.
            // Elite guards are produced by the existing elite recruitment profile, not invented here.
            RequireGarrisonLoadout(Need<GarrisonProfileSO>(Campaign + "Barracks garrison.asset"), barracks);
            RequireGarrisonLoadout(Need<GarrisonProfileSO>(Campaign + "Capital garrison.asset"), siege);
            using (var data = new SerializedObject(catalog))
            {
                if (Property(data, "campaignScenario").objectReferenceValue != scenario)
                    throw new InvalidOperationException("The demo catalog references a different campaign.");
                Property(data, "invaders");
                Property(data, "raidObjectives");
            }
            using (var data = new SerializedObject(scenario))
            {
                RequirePath(Property(data, "autonomy"), PolicyPath, true);
                foreach (var input in inputs)
                    if (!Contains(Property(data, "sources"), input.Source))
                        throw new InvalidOperationException("Autonomous source is not registered in the demo: " + input.Source.name);
            }
            CheckPath<ScoutRaidObjectiveSO>(ObjectivePath);
            CheckIdentity(ObjectivePath, "raid-objective:observe");
            CheckPath<AutonomousRaidSO>(PolicyPath);
            var existingPolicy = AssetDatabase.LoadAssetAtPath<AutonomousRaidSO>(PolicyPath);
            if (existingPolicy)
            {
                using var data = new SerializedObject(existingPolicy);
                RequirePath(Property(data, "scoutObjective"), ObjectivePath, false);
                CheckPolicyRows(Property(data, "sourceRosters"), inputs);
            }
            foreach (var input in inputs)
            {
                CheckPath<InvaderBlueprintSO>(input.InvaderPath);
                CheckIdentity(input.InvaderPath, input.InvaderId);
                CheckPath<RaidRosterSO>(input.RosterPath);
                CheckExistingGuard(input);
                CheckExistingRoster(input);
            }

            EnsureFolder(Root.TrimEnd('/'));
            var objective = CreateOnce<ScoutRaidObjectiveSO>(ObjectivePath, data =>
            {
                Property(data, "id").stringValue = "raid-objective:observe";
                Property(data, "label").stringValue = "던전 정찰";
                Property(data, "windup").doubleValue = 5;
            });
            var rosters = new RaidRosterSO[inputs.Length];
            var invaders = new InvaderBlueprintSO[inputs.Length];
            for (int i = 0; i < inputs.Length; i++)
            {
                var input = inputs[i];
                invaders[i] = CreateGuard(template, input);
                var guard = invaders[i];
                rosters[i] = CreateOnce<RaidRosterSO>(input.RosterPath, data =>
                {
                    var rows = Property(data, "entries");
                    rows.arraySize = 1;
                    var row = rows.GetArrayElementAtIndex(0);
                    row.FindPropertyRelative("invader").objectReferenceValue = guard;
                    row.FindPropertyRelative("count").intValue = input.Count;
                    row.FindPropertyRelative("recruitment").objectReferenceValue = input.SourceRecruitment;
                });
            }
            var policy = CreateOnce<AutonomousRaidSO>(PolicyPath, data =>
                Property(data, "scoutObjective").objectReferenceValue = objective);
            Edit(policy, data =>
            {
                var rows = Property(data, "sourceRosters");
                for (int i = 0; i < inputs.Length; i++)
                {
                    bool found = false;
                    for (int r = 0; r < rows.arraySize; r++)
                        found |= rows.GetArrayElementAtIndex(r).FindPropertyRelative("source").objectReferenceValue == inputs[i].Source;
                    if (found) continue;
                    var row = rows.GetArrayElementAtIndex(rows.arraySize++);
                    row.FindPropertyRelative("source").objectReferenceValue = inputs[i].Source;
                    row.FindPropertyRelative("roster").objectReferenceValue = rosters[i];
                }
            });
            Edit(catalog, data =>
            {
                Append(Property(data, "raidObjectives"), objective);
                foreach (var invader in invaders) Append(Property(data, "invaders"), invader);
            });
            Edit(scenario, data => Property(data, "autonomy").objectReferenceValue = policy);
            if (!EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"))
                throw new InvalidOperationException("Could not append the newly authored stable identities.");
            Debug.Log("Demo autonomous raid policy, real garrison rosters and scout objective installed. Existing shared sources and saves are unchanged.");
        }

        private static SourceInput ReadInput(string key, string name)
        {
            var input = new SourceInput
            {
                Key = key,
                Source = Need<RaidSourceSO>(Campaign + name + " source.asset"),
                Recruitment = Need<FortRecruitmentProfileSO>(Campaign + name + " recruitment.asset")
            };
            using var data = new SerializedObject(input.Recruitment);
            input.Species = Property(data, "species").objectReferenceValue;
            var weapon = Property(data, "weapon").objectReferenceValue;
            if (!input.Species || !weapon) throw new InvalidOperationException("Missing real recruitment species/weapon: " + name);
            var equipment = new List<Object> { weapon };
            var extra = Property(data, "additionalEquipment");
            for (int i = 0; i < extra.arraySize; i++)
            {
                var item = extra.GetArrayElementAtIndex(i).objectReferenceValue;
                if (!item) throw new InvalidOperationException("Missing recruitment equipment: " + name);
                equipment.Add(item);
            }
            input.Equipment = equipment.ToArray();
            using var source = new SerializedObject(input.Source);
            input.SourceRecruitment = Property(source, "recruitment").objectReferenceValue;
            if (input.SourceRecruitment && input.SourceRecruitment != input.Recruitment)
                throw new InvalidOperationException("Source recruitment differs from its real loadout: " + name);
            input.Count = Property(source, "count").intValue;
            if (input.Count < 1) throw new InvalidOperationException("Invalid source roster count: " + name);
            foreach (var item in equipment) RequireClean(item);
            RequireClean(input.Species);
            return input;
        }

        private static void RequireGarrisonLoadout(GarrisonProfileSO garrison, SourceInput input)
        {
            using var data = new SerializedObject(garrison);
            var units = Property(data, "units");
            for (int i = 0; i < units.arraySize; i++)
            {
                var row = units.GetArrayElementAtIndex(i);
                if (row.FindPropertyRelative("count").intValue > 0 &&
                    row.FindPropertyRelative("species").objectReferenceValue == input.Species &&
                    SameEquipment(row.FindPropertyRelative("equipment"), input.Equipment)) return;
            }
            throw new InvalidOperationException("No real garrison loadout matches " + input.Key + " on " + garrison.name);
        }

        private static void CheckExistingGuard(SourceInput input)
        {
            var guard = AssetDatabase.LoadAssetAtPath<InvaderBlueprintSO>(input.InvaderPath);
            if (!guard) return;
            using var data = new SerializedObject(guard);
            if (Property(data, "humanTraining").objectReferenceValue ||
                Property(data, "species").objectReferenceValue != input.Species ||
                !SameEquipment(Property(data, "equipment"), input.Equipment))
                throw new InvalidOperationException("Preserve the custom guard and resolve its recruitment loadout before installing: " + input.InvaderPath);
        }

        private static void CheckExistingRoster(SourceInput input)
        {
            var roster = AssetDatabase.LoadAssetAtPath<RaidRosterSO>(input.RosterPath);
            if (!roster) return;
            using var data = new SerializedObject(roster);
            var rows = Property(data, "entries");
            if (rows.arraySize != 1) throw new InvalidOperationException("Conflicting authored roster: " + input.RosterPath);
            var row = rows.GetArrayElementAtIndex(0);
            RequirePath(row.FindPropertyRelative("invader"), input.InvaderPath, false);
            if (row.FindPropertyRelative("recruitment").objectReferenceValue != input.SourceRecruitment ||
                row.FindPropertyRelative("count").intValue < 1)
                throw new InvalidOperationException("Conflicting authored recruitment/count: " + input.RosterPath);
        }

        private static void CheckPolicyRows(SerializedProperty rows, SourceInput[] inputs)
        {
            var seen = new HashSet<Object>();
            for (int i = 0; i < rows.arraySize; i++)
            {
                var row = rows.GetArrayElementAtIndex(i);
                var source = row.FindPropertyRelative("source").objectReferenceValue;
                var roster = row.FindPropertyRelative("roster");
                if (!source || !seen.Add(source) || !roster.objectReferenceValue)
                    throw new InvalidOperationException("Missing or repeated authored autonomous source/roster.");
                foreach (var input in inputs)
                    if (source == input.Source) RequirePath(roster, input.RosterPath, false);
            }
        }

        private static InvaderBlueprintSO CreateGuard(InvaderBlueprintSO template, SourceInput input)
        {
            var existing = AssetDatabase.LoadAssetAtPath<InvaderBlueprintSO>(input.InvaderPath);
            if (existing) return existing;
            var created = Object.Instantiate(template);
            try
            {
                using var data = new SerializedObject(created);
                Property(data, "id").stringValue = input.InvaderId;
                Property(data, "humanTraining").objectReferenceValue = null;
                Property(data, "species").objectReferenceValue = input.Species;
                var equipment = Property(data, "equipment");
                equipment.arraySize = input.Equipment.Length;
                for (int i = 0; i < input.Equipment.Length; i++) equipment.GetArrayElementAtIndex(i).objectReferenceValue = input.Equipment[i];
                data.ApplyModifiedPropertiesWithoutUndo();
                created.name = input.Key + " guard";
                AssetDatabase.CreateAsset(created, input.InvaderPath);
                AssetDatabase.SaveAssetIfDirty(created);
                return created;
            }
            catch { if (!AssetDatabase.Contains(created)) Object.DestroyImmediate(created); throw; }
        }

        private static bool SameEquipment(SerializedProperty array, Object[] equipment)
        {
            if (array.arraySize != equipment.Length) return false;
            var remaining = new List<Object>(equipment);
            for (int i = 0; i < array.arraySize; i++)
                if (!remaining.Remove(array.GetArrayElementAtIndex(i).objectReferenceValue)) return false;
            return remaining.Count == 0;
        }

        private static T Need<T>(string path) where T : Object
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path)
                ?? throw new InvalidOperationException("Missing " + typeof(T).Name + ": " + path);
            RequireClean(asset);
            return asset;
        }
        private static void RequireClean(Object asset)
        {
            if (EditorUtility.IsDirty(asset)) throw new InvalidOperationException("Preserve unsaved edits before installing: " + AssetDatabase.GetAssetPath(asset));
        }
        private static void CheckPath<T>(string path) where T : Object
        {
            var asset = AssetDatabase.LoadMainAssetAtPath(path);
            if (asset && asset is not T) throw new InvalidOperationException("Conflicting asset type: " + path);
            if (asset) RequireClean(asset);
        }
        private static void CheckIdentity(string path, string expected)
        {
            var asset = AssetDatabase.LoadMainAssetAtPath(path);
            if (!asset) return;
            using var data = new SerializedObject(asset);
            if (Property(data, "id").stringValue != expected) throw new InvalidOperationException("Conflicting authored identity: " + path);
        }
        private static void RequirePath(SerializedProperty field, string path, bool allowEmpty)
        {
            if (allowEmpty && !field.objectReferenceValue) return;
            if (AssetDatabase.GetAssetPath(field.objectReferenceValue) != path)
                throw new InvalidOperationException("Conflicting authored relation: " + field.propertyPath + " on " + field.serializedObject.targetObject.name);
        }
        private static SerializedProperty Property(SerializedObject data, string name) => data.FindProperty(name)
            ?? throw new InvalidOperationException("Missing serialized field " + name + " on " + data.targetObject.name);
        private static bool Contains(SerializedProperty array, Object value)
        {
            for (int i = 0; i < array.arraySize; i++) if (array.GetArrayElementAtIndex(i).objectReferenceValue == value) return true;
            return false;
        }
        private static void Append(SerializedProperty array, Object value)
        { if (!Contains(array, value)) array.GetArrayElementAtIndex(array.arraySize++).objectReferenceValue = value; }
        private static void Edit(Object target, Action<SerializedObject> edit)
        {
            using var data = new SerializedObject(target);
            edit(data);
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(target);
        }
        private static T CreateOnce<T>(string path, Action<SerializedObject> initialize) where T : ScriptableObject
        {
            var existing = AssetDatabase.LoadAssetAtPath<T>(path);
            if (existing) return existing;
            var created = ScriptableObject.CreateInstance<T>();
            try
            {
                using (var data = new SerializedObject(created)) { initialize(data); data.ApplyModifiedPropertiesWithoutUndo(); }
                AssetDatabase.CreateAsset(created, path);
                AssetDatabase.SaveAssetIfDirty(created);
                return created;
            }
            catch { if (!AssetDatabase.Contains(created)) Object.DestroyImmediate(created); throw; }
        }
        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int slash = path.LastIndexOf('/');
            string parent = path.Substring(0, slash);
            EnsureFolder(parent);
            if (string.IsNullOrEmpty(AssetDatabase.CreateFolder(parent, path.Substring(slash + 1))))
                throw new InvalidOperationException("Could not create authoring folder: " + path);
        }
    }
}
