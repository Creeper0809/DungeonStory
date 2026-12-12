using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        public static void VerifyWeaponCoreForBatch()
        {
            RequireBatch();
            var results = new List<string>();
            try
            {
                // Base outfit setup preserves migrated definitions; weapon import also checks source relations.
                WorldEquipmentAssetSetup.EnsureAssets();
                WorldWeaponAssetSetup.EnsureAssets();
                WorldWeaponAppearanceAssetSetup.EnsureAssets();
                VerifyWeaponContentRoots(results);
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_WEAPON_PUBLISH") == "1") {
                    if (!EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities")) throw new InvalidOperationException("Cannot append migrated content identities.");
                }
                int cases = RunWeaponPublicTests(typeof(WeaponRulesMigrationTests), results);
                RunWeaponPublicTests(typeof(WeaponUseMigrationTests), results);
                if (cases != 34) throw new InvalidOperationException("Expected 34 weapon rule contract cases; found " + cases);
                File.WriteAllLines(EvidencePath("weapon-core-contracts.txt"), results);
                if (results.Any(row => row.StartsWith("FAIL ", StringComparison.Ordinal)))
                    throw new InvalidOperationException("Weapon contracts failed; see weapon-core-contracts.txt.");
                Debug.Log("WEAPON_CORE=PASS; public rule cases=" + cases + "; weapon/material/ammunition SO=31/12/23; appearance pairs=62. Appearance references validated; renderer compilation requires the normal presentation entry point.");
                EditorApplication.Exit(0);
            }
            catch (Exception error)
            {
                results.Add("FAIL weapon-core " + error);
                File.WriteAllLines(EvidencePath("weapon-core-contracts.txt"), results);
                Debug.LogException(error);
                EditorApplication.Exit(1);
            }
        }

        private static int RunWeaponPublicTests(Type testType, List<string> results)
        {
            int count = 0;
            foreach (var method in testType.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly).OrderBy(method => method.Name, StringComparer.Ordinal))
            {
                var cases = method.GetCustomAttributes<TestCaseAttribute>().ToArray();
                if (cases.Length == 0 && method.GetCustomAttribute<TestAttribute>() == null) continue;
                IEnumerable<object[]> arguments = cases.Length == 0 ? new[] { Array.Empty<object>() } : cases.Select(row => row.Arguments);
                foreach (var row in arguments)
                {
                    string label = testType.Name + "." + method.Name + "(" + string.Join(",", row.Select(value => value?.ToString() ?? "null")) + ")";
                    try
                    {
                        var parameters = method.GetParameters();
                        var converted = new object[row.Length];
                        for (int i = 0; i < row.Length; i++)
                            converted[i] = row[i] == null || parameters[i].ParameterType.IsInstanceOfType(row[i]) ? row[i] :
                                parameters[i].ParameterType.IsEnum ? Enum.ToObject(parameters[i].ParameterType, row[i]) :
                                Convert.ChangeType(row[i], parameters[i].ParameterType, System.Globalization.CultureInfo.InvariantCulture);
                        method.Invoke(method.IsStatic ? null : Activator.CreateInstance(testType), converted);
                        results.Add("PASS " + label);
                    }
                    catch (Exception error)
                    {
                        results.Add("FAIL " + label + " " + (error is TargetInvocationException invocation ? invocation.InnerException : error));
                    }
                    count++;
                }
            }
            return count;
        }

        private static void VerifyWeaponContentRoots(List<string> results)
        {
            const string root = WorldContentAssetSetup.Folder;
            var world = WorldPassageAssetSetup.Require<WorldContentCatalogSO>(root + "/WorldCatalog.asset");
            using var worldData = new SerializedObject(world);
            var equipment = worldData.FindProperty("equipment").objectReferenceValue as EquipmentCatalogSO ?? throw new InvalidOperationException("World catalog is missing equipment.");
            using var equipmentData = new SerializedObject(equipment);
            var items = new HashSet<WorldItemSO>();
            var itemIds = new HashSet<string>(StringComparer.Ordinal);
            var itemRows = worldData.FindProperty("items");
            for (int i = 0; i < itemRows.arraySize; i++)
            {
                var item = itemRows.GetArrayElementAtIndex(i).objectReferenceValue as WorldItemSO;
                if (item == null || !items.Add(item) || !itemIds.Add(item.Id)) throw new InvalidOperationException("Missing or duplicate registered world item.");
            }
            var materials = equipment.CompileMaterials();
            var ammunition = equipment.CompileAmmunition();
            if (materials.Length != 12 || ammunition.Length != 23) throw new InvalidOperationException("Unexpected material or ammunition root count.");
            foreach (string relationship in new[] { "materials", "ammunition" })
            {
                var rows = equipmentData.FindProperty(relationship);
                for (int i = 0; i < rows.arraySize; i++)
                {
                    using var row = new SerializedObject(rows.GetArrayElementAtIndex(i).objectReferenceValue);
                    if (!items.Contains(row.FindProperty("item").objectReferenceValue as WorldItemSO))
                        throw new InvalidOperationException("Unregistered " + relationship + " item.");
                }
            }
            equipment.Compile(item =>
            {
                if (!items.Contains(item)) throw new InvalidOperationException("Unregistered equipment item.");
                using var data = new SerializedObject(item);
                if (data.FindProperty("handling").intValue != (int)WorldItemHandling.Individual) throw new InvalidOperationException("Equipment item is counted.");
                return item.Id;
            });
            var weapons = new HashSet<EquipmentDefinitionSO>();
            var weaponIds = new HashSet<string>(StringComparer.Ordinal);
            var definitions = equipmentData.FindProperty("definitions");
            for (int i = 0; i < definitions.arraySize; i++)
            {
                var definition = definitions.GetArrayElementAtIndex(i).objectReferenceValue as EquipmentDefinitionSO;
                using var data = new SerializedObject(definition);
                var features = data.FindProperty("features");
                for (int j = 0; j < features.arraySize; j++)
                {
                    if (features.GetArrayElementAtIndex(j).objectReferenceValue is not WeaponSpecSO source) continue;
                    var compiled = source.CompileWeapon(); source.Compile();
                    if (!weapons.Add(definition) || !weaponIds.Add(compiled.Id)) throw new InvalidOperationException("Duplicate weapon feature or identity.");
                    if (!materials.Any(material => material.Id == compiled.Material.Id) || compiled.Ammunition.Any(round => !ammunition.Any(registered => registered.Item == round.Item)))
                        throw new InvalidOperationException("Weapon uses unregistered material or ammunition: " + compiled.Id);
                }
            }
            if (weapons.Count != 31) throw new InvalidOperationException("Expected 31 registered weapon definitions.");
            VerifyWeaponAppearanceRoots(weapons);
            results.Add("PASS content roots: 31 compiled weapon features, 12 materials, 23 ammunition profiles, all typed item relationships registered; 62 appearance pairs have registered rigs and visible sprites.");
            results.Add("SCOPE appearance validation inspects authored references and transforms; internal presentation compilation is exercised only through the normal renderer entry point.");
        }

        private static void VerifyWeaponAppearanceRoots(HashSet<EquipmentDefinitionSO> weapons)
        {
            var catalog = WorldPassageAssetSetup.Require<CharacterAppearanceCatalogSO>("Assets/Scripts/World/Presentation/Resources/EquipmentAppearanceCatalog.asset");
            using var data = new SerializedObject(catalog);
            var rigs = new HashSet<CharacterRenderRigSO>();
            var rigRows = data.FindProperty("rigs");
            for (int i = 0; i < rigRows.arraySize; i++)
            {
                var rig = rigRows.GetArrayElementAtIndex(i).objectReferenceValue as CharacterRenderRigSO;
                if (rig == null || !rigs.Add(rig)) throw new InvalidOperationException("Missing or duplicate appearance rig.");
                using var rigData = new SerializedObject(rig);
                if (rigData.FindProperty("bodyPlan").objectReferenceValue == null) throw new InvalidOperationException("Rig has no body plan.");
            }
            if (rigs.Count != 2) throw new InvalidOperationException("Expected two weapon body rigs.");
            var pairs = new HashSet<(EquipmentDefinitionSO, CharacterRenderRigSO)>();
            var rows = data.FindProperty("appearances");
            for (int i = 0; i < rows.arraySize; i++)
            {
                var appearance = rows.GetArrayElementAtIndex(i).objectReferenceValue as EquipmentAppearanceSO;
                if (appearance == null) throw new InvalidOperationException("Missing appearance reference.");
                using var entry = new SerializedObject(appearance);
                var equipment = entry.FindProperty("equipment").objectReferenceValue as EquipmentDefinitionSO;
                if (!weapons.Contains(equipment)) continue;
                var rig = entry.FindProperty("rig").objectReferenceValue as CharacterRenderRigSO;
                if (!rigs.Contains(rig) || !pairs.Add((equipment, rig))) throw new InvalidOperationException("Unregistered or duplicate weapon rig relationship.");
                var pieces = entry.FindProperty("pieces");
                if (pieces.arraySize == 0) throw new InvalidOperationException("Empty weapon appearance.");
                for (int j = 0; j < pieces.arraySize; j++)
                {
                    var piece = pieces.GetArrayElementAtIndex(j);
                    var sprite = piece.FindPropertyRelative("sprite").objectReferenceValue as Sprite;
                    var scale = piece.FindPropertyRelative("scale").vector2Value;
                    var offset = piece.FindPropertyRelative("offset").vector2Value;
                    if (sprite == null || !float.IsFinite(scale.x) || !float.IsFinite(scale.y) || scale.x == 0 || scale.y == 0 || !float.IsFinite(offset.x) || !float.IsFinite(offset.y))
                        throw new InvalidOperationException("Missing weapon sprite or invalid transform.");
                    if (piece.FindPropertyRelative("mountIndex").intValue != 0)
                        throw new InvalidOperationException("Weapon glyph must follow its first selected hand.");
                }
            }
            if (pairs.Count != 62 || weapons.Any(weapon => rigs.Any(rig => !pairs.Contains((weapon, rig)))))
                throw new InvalidOperationException("Missing weapon appearance for one of the two rigs.");
        }
    }
}
