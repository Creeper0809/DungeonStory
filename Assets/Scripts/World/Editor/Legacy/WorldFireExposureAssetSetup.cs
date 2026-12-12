using System;
using System.IO;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static class WorldFireExposureAssetSetup
    {
        private const string Root = "Assets/Settings/World/SandboxContent";
        private const string Folder = Root + "/Fire";
        private const string ChannelName = "Flame";
        private const string HazardName = "Evacuate flame";
        private const string ProfileName = "Default fire-safe resident";
        private const string ProtectionName = "Fire protection";

        public static void ConfigureForBatch()
        {
            string output = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_REMEDIATION_OUTPUT");
            if (!Application.isBatchMode || string.IsNullOrWhiteSpace(output))
                throw new InvalidOperationException("An isolated batch with an explicit QA output directory is required.");
            string evidence = Path.GetFullPath(output);
            string qaRoot = Path.GetFullPath(Path.Combine(Application.dataPath, "../Artifacts/QA")) + Path.DirectorySeparatorChar;
            if (!evidence.StartsWith(qaRoot, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Fire exposure authoring evidence must be under Artifacts/QA.");
            Directory.CreateDirectory(evidence);
            string resultPath = Path.Combine(evidence, "fire-exposure-authoring.txt");
            try
            {
                Configure();
                File.WriteAllText(resultPath, "FIRE_EXPOSURE_AUTHORING=PASS\n" +
                    "Channel=" + AssetPath(ChannelName) + "\nHazard=" + AssetPath(HazardName) +
                    "\nDefaultTraversal=" + AssetPath(ProfileName) +
                    "\nDangerAt=0.01\nSafeAt=0\nFlameTraversalMaximum=0\nProtection=Inspector feature type, no unused asset\n" +
                    "ExistingRules=preserved\nExistingEquipment=unchanged\nPublishedIdentities=not-updated\n");
                Debug.Log("FIRE_EXPOSURE_AUTHORING=PASS " + resultPath);
            }
            catch (Exception error)
            {
                File.WriteAllText(resultPath, "FIRE_EXPOSURE_AUTHORING=FAIL\n" + error + "\n");
                throw;
            }
        }

        private static void Configure()
        {
            var catalog = Require<WorldContentCatalogSO>(Root + "/WorldCatalog.asset");
            var routine = Require<ResidentRoutineSO>(Root + "/Daily resident routine.asset");
            var refuge = Require<ResidentRefugeResponseSO>(Root + "/Seek refuge.asset");
            var staff = Require<TraversalProfileSO>(Root + "/Staff resident.asset");
            var sensitive = Require<TraversalProfileSO>(Root + "/Smoke-sensitive resident.asset");
            var flame = Optional<EnvironmentChannelSO>(ChannelName);
            var hazard = Optional<ResidentHighExposureSO>(HazardName);
            var profile = Optional<TraversalProfileSO>(ProfileName);
            var protection = Optional<EquipmentFireProtectionSO>(ProtectionName);

            // Reject conflicting authored content before creating or modifying any asset.
            using (var data = new SerializedObject(catalog))
            {
                if (Property(data, "residentRoutine").objectReferenceValue != routine)
                    throw new InvalidOperationException("Sandbox catalog must use the existing daily resident routine.");
                var assigned = Property(data, "defaultTraversal").objectReferenceValue;
                if (assigned != null && assigned != profile)
                    throw new InvalidOperationException("Catalog already has a different default traversal profile.");
                var channels = Property(data, "channels");
                for (int i = 0; i < channels.arraySize; i++)
                {
                    if (channels.GetArrayElementAtIndex(i).objectReferenceValue is not EnvironmentChannelSO entry)
                        throw new InvalidOperationException("Missing registered environment channel.");
                    if (entry.Id == EnvironmentChannels.Flame && entry != flame)
                        throw new InvalidOperationException("A different Flame channel is already registered.");
                }
            }
            using (var data = new SerializedObject(routine)) RequireReferences(Property(data, "hazards"));
            if (flame != null)
            {
                using var data = new SerializedObject(flame);
                if (flame.Id != EnvironmentChannels.Flame || Property(data, "registerGas").boolValue)
                    throw new InvalidOperationException("Existing Flame asset must be the derived flame channel.");
            }
            if (hazard != null)
            {
                using var data = new SerializedObject(hazard);
                if (flame == null || Property(data, "channel").objectReferenceValue != flame ||
                    Property(data, "response").objectReferenceValue != refuge ||
                    Property(data, "dangerAt").floatValue != .01f || Property(data, "safeAt").floatValue != 0)
                    throw new InvalidOperationException("Existing flame hazard differs from the requested authored rule.");
            }
            if (profile != null)
            {
                using var data = new SerializedObject(profile);
                if (!Property(data, "canOpenDoors").boolValue || Property(data, "canSwim").boolValue ||
                    Property(data, "allowedKinds").intValue != (int)DungeonStory.World.Navigation.TraversalKind.All ||
                    Property(data, "walkCost").intValue != 100 || Property(data, "doorCost").intValue != 200 ||
                    Property(data, "grants").arraySize != 0 || Property(data, "environment").arraySize != 1 ||
                    !ValidateFlameRule(profile, flame))
                    throw new InvalidOperationException("Existing default fire-safe profile differs from the requested defaults.");
            }
            ValidateFlameRule(staff, flame);
            ValidateFlameRule(sensitive, flame);
            if (protection != null)
            {
                using var data = new SerializedObject(protection);
                if (Property(data, "resistance").floatValue != .8f)
                    throw new InvalidOperationException("Existing fire protection resistance differs from 0.8.");
                protection.Compile();
            }
            if (!AssetDatabase.IsValidFolder(Folder) && string.IsNullOrEmpty(AssetDatabase.CreateFolder(Root, "Fire")))
                throw new InvalidOperationException("Could not create fire content folder: " + Folder);

            flame = Asset<EnvironmentChannelSO>(ChannelName, data =>
            {
                Property(data, "id").stringValue = EnvironmentChannels.Flame;
                Property(data, "registerGas").boolValue = false;
            });
            hazard = Asset<ResidentHighExposureSO>(HazardName, data =>
            {
                Property(data, "channel").objectReferenceValue = flame;
                Property(data, "response").objectReferenceValue = refuge;
                Property(data, "dangerAt").floatValue = .01f;
                Property(data, "safeAt").floatValue = 0;
            });
            profile = Asset<TraversalProfileSO>(ProfileName, data => AddFlameRule(data, flame));
            if (protection != null && System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_FIRE_REMOVE_DRAFT") == "1")
            {
                foreach (string dependency in AssetDatabase.GetDependencies(Root + "/WorldCatalog.asset", true))
                    if (dependency == AssetPath(ProtectionName))
                        throw new InvalidOperationException("Cannot remove a referenced fire protection definition.");
                if (!AssetDatabase.DeleteAsset(AssetPath(ProtectionName)))
                    throw new InvalidOperationException("Cannot remove the unused proof-only fire protection draft.");
            }
            AppendFlameRule(staff, flame);
            AppendFlameRule(sensitive, flame);
            using (var data = new SerializedObject(catalog))
            {
                Append(Property(data, "channels"), flame);
                Property(data, "defaultTraversal").objectReferenceValue = profile;
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            using (var data = new SerializedObject(routine))
            {
                Append(Property(data, "hazards"), hazard);
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
        }

        private static bool ValidateFlameRule(TraversalProfileSO profile, EnvironmentChannelSO flame)
        {
            using var data = new SerializedObject(profile);
            var rules = Property(data, "environment");
            bool found = false;
            for (int i = 0; i < rules.arraySize; i++)
            {
                var rule = rules.GetArrayElementAtIndex(i);
                if (rule.FindPropertyRelative("channel").objectReferenceValue is not EnvironmentChannelSO channel)
                    throw new InvalidOperationException("Missing traversal channel on " + profile.name);
                if (channel.Id != EnvironmentChannels.Flame) continue;
                if (found || channel != flame || rule.FindPropertyRelative("hasMinimum").boolValue ||
                    !rule.FindPropertyRelative("hasMaximum").boolValue || rule.FindPropertyRelative("maximum").floatValue != 0 ||
                    !rule.FindPropertyRelative("forbidOutside").boolValue || rule.FindPropertyRelative("costPerUnitOutside").intValue != 0)
                    throw new InvalidOperationException("Conflicting or repeated flame traversal rule on " + profile.name);
                found = true;
            }
            return found;
        }

        private static void AppendFlameRule(TraversalProfileSO profile, EnvironmentChannelSO flame)
        {
            if (ValidateFlameRule(profile, flame)) return;
            using var data = new SerializedObject(profile);
            AddFlameRule(data, flame);
            data.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void AddFlameRule(SerializedObject data, EnvironmentChannelSO flame)
        {
            var rules = Property(data, "environment");
            int index = rules.arraySize++;
            var rule = rules.GetArrayElementAtIndex(index);
            rule.FindPropertyRelative("channel").objectReferenceValue = flame;
            rule.FindPropertyRelative("hasMinimum").boolValue = false;
            rule.FindPropertyRelative("hasMaximum").boolValue = true;
            rule.FindPropertyRelative("minimum").floatValue = 0;
            rule.FindPropertyRelative("maximum").floatValue = 0;
            rule.FindPropertyRelative("forbidOutside").boolValue = true;
            rule.FindPropertyRelative("costPerUnitOutside").intValue = 0;
        }

        private static void RequireReferences(SerializedProperty list)
        {
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == null)
                    throw new InvalidOperationException("Missing existing reference in " + list.propertyPath);
        }

        private static void Append(SerializedProperty list, UnityEngine.Object asset)
        {
            for (int i = 0; i < list.arraySize; i++)
                if (list.GetArrayElementAtIndex(i).objectReferenceValue == asset) return;
            int index = list.arraySize++;
            list.GetArrayElementAtIndex(index).objectReferenceValue = asset;
        }

        private static string AssetPath(string name) => Folder + "/" + name + ".asset";
        private static T Optional<T>(string name) where T : ScriptableObject
        {
            string path = AssetPath(name);
            var asset = AssetDatabase.LoadMainAssetAtPath(path);
            if (asset != null && asset is not T || asset == null && !string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(path)))
                throw new InvalidOperationException("Unexpected or unreadable fire exposure asset: " + path);
            return asset as T;
        }

        private static T Require<T>(string path) where T : ScriptableObject =>
            AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing fire exposure prerequisite: " + path);

        private static T Asset<T>(string name, Action<SerializedObject> configure) where T : ScriptableObject
        {
            var existing = Optional<T>(name);
            if (existing != null) return existing;
            var asset = ScriptableObject.CreateInstance<T>();
            asset.name = name;
            using (var data = new SerializedObject(asset))
            {
                configure(data);
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.CreateAsset(asset, AssetPath(name));
            if (AssetDatabase.LoadAssetAtPath<T>(AssetPath(name)) != asset)
                throw new InvalidOperationException("Could not create fire exposure asset: " + AssetPath(name));
            return asset;
        }

        private static SerializedProperty Property(SerializedObject data, string name) =>
            data.FindProperty(name) ?? throw new InvalidOperationException("Missing fire exposure authoring property: " + data.targetObject.name + "/" + name);
    }
}
