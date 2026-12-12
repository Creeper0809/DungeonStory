using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using static DungeonStory.World.Editor.WorldPassageAssetSetup;

namespace DungeonStory.World.Editor
{
    public static class WorldPerformanceImport
    {
        private const string Sandbox = WorldContentAssetSetup.Folder;
        private const string Destination = Sandbox + "/Performance";
        private const string Formulas = "Assets/Resources/SO/V27/CharacterPerformance/Formulas";
        private const string Skills = "Assets/Resources/SO/V25/Proficiencies";

        // V27 PhysicalMobility is the Walking capacity in the new world.
        private static readonly string[] CapacityIds = {
            "mental-maintenance", "visual-discernment", "auditory-sensing", "respiratory-exchange",
            "power-circulation", "intake-processing", "purification-processing", "vitality-response",
            "physical-power", "precision-manipulation", "walking", "communication", "arcane-conduction", "immune-defense"
        };

        [MenuItem("DungeonStory/World/Import Character Performance")]
        public static void Generate()
        {
            var catalog = Require<WorldContentCatalogSO>(Sandbox + "/WorldCatalog.asset");
            using var data = new SerializedObject(catalog);
            var list = data.FindProperty("characterPerformance");
            var native = new Dictionary<string, CharacterPerformanceSO>(StringComparer.Ordinal);
            var registered = new HashSet<CharacterPerformanceSO>();
            for (int i = 0; i < list.arraySize; i++)
            {
                var asset = list.GetArrayElementAtIndex(i).objectReferenceValue as CharacterPerformanceSO;
                if (!asset || !registered.Add(asset))
                    throw new InvalidOperationException($"Missing or repeated formula in WorldCatalog.characterPerformance[{i}].");
                Index(native, asset);
            }
            foreach (string slot in new[] { "haulingSpeed", "constructionSpeed", "nutritionEfficiency" })
            {
                var asset = data.FindProperty(slot).objectReferenceValue as CharacterPerformanceSO;
                if (!asset) throw new InvalidOperationException("Install the pilot content before importing WorldCatalog." + slot);
                Index(native, asset);
            }

            if (!AssetDatabase.IsValidFolder(Destination)) AssetDatabase.CreateFolder(Sandbox, "Performance");
            var capacities = NativeAssets<BodyCapacitySO>();
            var skills = NativeAssets<WorkProficiencySO>();
            foreach (var source in Sources(Skills))
            {
                using var row = new SerializedObject(source);
                string id = RequiredText(row, "stableId");
                if (!skills.ContainsKey(id))
                {
                    var asset = Create<WorkProficiencySO>("Performance/" + source.name,
                        target => target.FindProperty("id").stringValue = id);
                    Index(skills, asset, id);
                }
            }

            var imported = new HashSet<string>(StringComparer.Ordinal);
            foreach (var source in Sources(Formulas))
            {
                using var row = new SerializedObject(source);
                string id = RequiredText(row, "formulaId");
                if (!imported.Add(id)) throw new InvalidOperationException("Repeated V27 formula " + id);
                if (!native.TryGetValue(id, out var asset))
                {
                    asset = Create<CharacterPerformanceSO>("Performance/" + source.name, target =>
                    {
                        target.FindProperty("id").stringValue = id;
                        CopyMetadata(row, target);
                        CopySkill(row, target, "primary", skills);
                        CopySkill(row, target, "secondary", skills);
                        target.FindProperty("secondaryWeight").doubleValue = Number(row.FindProperty("secondaryProficiencyWeight"));
                        CopyInputs(row, target, capacities);
                    });
                    Index(native, asset, id);
                }
                else if (!registered.Contains(asset))
                {
                    // The three pilot assets already own their authored inputs and skill bindings.
                    using var target = new SerializedObject(asset);
                    CopyMetadata(row, target);
                    if (target.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(asset);
                }
                Append(list, asset);
            }
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(catalog);
            Debug.Log($"Registered {imported.Count} V27 formula definitions in {catalog.name}.");
        }

        [MenuItem("DungeonStory/World/Install Character Performance Actions")]
        public static void InstallActions()
        {
            Generate();
            var catalog = Require<WorldContentCatalogSO>(Sandbox + "/WorldCatalog.asset");
            using var data = new SerializedObject(catalog);
            var formulas = new Dictionary<string, CharacterPerformanceSO>(StringComparer.Ordinal);
            var list = data.FindProperty("characterPerformance");
            for (int i = 0; i < list.arraySize; i++)
            {
                var row = (CharacterPerformanceSO)list.GetArrayElementAtIndex(i).objectReferenceValue;
                formulas.Add(row.Id, row);
            }
            void Bind(SerializedObject target, string field, string id)
            {
                var slot = target.FindProperty(field);
                if (!slot.objectReferenceValue) slot.objectReferenceValue = formulas[id];
            }
            Bind(data, "movementSpeed", "performance:survival:movement-speed");
            Bind(data, "combatMovement", "performance:combat:movement");
            Bind(data, "combatMeleePower", "performance:combat:melee-power");
            Bind(data, "combatMeleeHit", "performance:combat:melee-hit");
            Bind(data, "combatRangedHit", "performance:combat:ranged-hit");
            Bind(data, "combatArcanePower", "performance:combat:arcane-power");
            Bind(data, "carryingLimit", "performance:survival:haul-capacity");
            Bind(data, "restockingSpeed", "performance:work:restock:speed");
            Bind(data, "cookingSpeed", "performance:work:cook:speed");
            Bind(data, "spending", "performance:social:spending");
            Bind(data, "receptionSpeed", "performance:work:reception:speed");
            if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(catalog);
            foreach (var row in new[] { ("Core siege", "performance:combat:melee-power"), ("Warehouse raid", "performance:survival:haul-capacity") })
            {
                using var objective = new SerializedObject(Require<RaidObjectiveSO>(Sandbox + "/" + row.Item1 + ".asset"));
                Bind(objective, "outcomePerformance", row.Item2);
                if (objective.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(objective.targetObject);
            }
            HarvestPerformanceAssetSetup.Install(formulas);
            CaptivePerformanceAssetSetup.Install(formulas);
            WorldResidentAssetSetup.InstallPerformanceBindings();
            AssetDatabase.SaveAssets();
        }



        private static void CopyMetadata(SerializedObject source, SerializedObject target)
        {
            target.FindProperty("displayName").stringValue = RequiredText(source, "displayName");
            target.FindProperty("domain").intValue = source.FindProperty("domain").intValue;
            target.FindProperty("resultChannel").intValue = source.FindProperty("resultChannel").intValue;
            target.FindProperty("baseValue").doubleValue = Number(source.FindProperty("baseValue"));
            target.FindProperty("effectTarget").stringValue = source.FindProperty("gameplayEffectTargetId").stringValue;
            target.FindProperty("executionWorkType").stringValue = source.FindProperty("executionWorkTypeId").stringValue;
        }

        private static void CopySkill(SerializedObject source, SerializedObject target, string slot,
            Dictionary<string, WorkProficiencySO> skills)
        {
            string key = source.FindProperty(slot + "ProficiencyId").stringValue;
            if (string.IsNullOrEmpty(key)) return;
            if (key.StartsWith("selector:", StringComparison.Ordinal))
            {
                target.FindProperty(slot + "Selector").stringValue = key;
                return;
            }
            if (!skills.TryGetValue(key, out var proficiency))
                throw new InvalidOperationException($"{source.targetObject.name} has unknown {slot} proficiency '{key}'.");
            target.FindProperty(slot + "Proficiency").objectReferenceValue = proficiency;
        }

        private static void CopyInputs(SerializedObject source, SerializedObject target, Dictionary<string, BodyCapacitySO> capacities)
        {
            var rows = source.FindProperty("capacityInputs");
            var inputs = target.FindProperty("inputs");
            inputs.arraySize = rows.arraySize;
            for (int i = 0; i < rows.arraySize; i++)
            {
                var from = rows.GetArrayElementAtIndex(i);
                var to = inputs.GetArrayElementAtIndex(i);
                int ordinal = from.FindPropertyRelative("capacityId").intValue;
                if ((uint)ordinal >= (uint)CapacityIds.Length ||
                    !capacities.TryGetValue("capacity:" + CapacityIds[ordinal], out var capacity))
                    throw new InvalidOperationException($"{source.targetObject.name} input {i} has unresolved capacity {ordinal}.");
                to.FindPropertyRelative("capacity").objectReferenceValue = capacity;
                to.FindPropertyRelative("weight").doubleValue = Number(from.FindPropertyRelative("weight"));
                to.FindPropertyRelative("role").intValue = from.FindPropertyRelative("role").intValue;
                to.FindPropertyRelative("requiredThreshold").doubleValue = Number(from.FindPropertyRelative("requiredThreshold"));
            }
        }

        // Keep authored decimal values (e.g. the 0.2 secondary limit) when widening the V27 floats.
        private static double Number(SerializedProperty source) => (double)(decimal)source.floatValue;

        private static IEnumerable<ScriptableObject> Sources(string folder)
        {
            var paths = Directory.GetFiles(folder, "*.asset").OrderBy(path => path, StringComparer.Ordinal).ToArray();
            if (paths.Length == 0) throw new InvalidOperationException("No source definitions in " + folder);
            foreach (string path in paths) yield return Require<ScriptableObject>(path.Replace('\\', '/'));
        }

        private static Dictionary<string, T> NativeAssets<T>() where T : ScriptableObject
        {
            var result = new Dictionary<string, T>(StringComparer.Ordinal);
            foreach (string guid in AssetDatabase.FindAssets("t:" + typeof(T).Name, new[] { Sandbox }))
                Index(result, Require<T>(AssetDatabase.GUIDToAssetPath(guid)));
            return result;
        }

        private static void Index<T>(Dictionary<string, T> index, T asset, string expected = null) where T : ScriptableObject
        {
            using var data = new SerializedObject(asset);
            string id = RequiredText(data, "id");
            if ((expected != null && expected != id) || (index.TryGetValue(id, out var other) && other != asset))
                throw new InvalidOperationException($"Conflicting world identity '{id}' at {AssetDatabase.GetAssetPath(asset)}.");
            index[id] = asset;
        }

        private static string RequiredText(SerializedObject source, string field)
        {
            string value = source.FindProperty(field)?.stringValue;
            if (string.IsNullOrWhiteSpace(value))
                throw new InvalidOperationException($"Missing {field} on {AssetDatabase.GetAssetPath(source.targetObject)}.");
            return value;
        }
    }
}
