using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Combat;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    internal static class WorldWeaponAssetSetup
    {
        private const string Root = WorldContentAssetSetup.Folder;
        private const string Folder = Root + "/Equipment/Weapons";
        private const string Legacy = "Assets/Resources/SO";

        internal static void EnsureAssets()
        {
            EnsureFolder(Folder);
            var catalog = Require<WorldContentCatalogSO>(Root + "/WorldCatalog.asset");
            var equipment = Require<EquipmentCatalogSO>(Root + "/Equipment/Equipment catalog.asset");
            var layer = Require<EquipmentWearLayerSO>(Root + "/Equipment/Layer grip.asset");
            var hand = Require<BodyAttachmentKindSO>(Root + "/Equipment/Attachment hand.asset");
            var sourceItems = SourceItems();
            var worldItems = AssetDatabase.FindAssets("t:WorldItemSO", new[] { Root })
                .Select(guid => Require<WorldItemSO>(AssetDatabase.GUIDToAssetPath(guid)))
                .ToDictionary(item => item.Id, StringComparer.Ordinal);
            using var catalogData = new SerializedObject(catalog);
            using var equipmentData = new SerializedObject(equipment);

            WorldItemSO Item(string id)
            {
                if (worldItems.TryGetValue(id, out var found))
                {
                    WorldPassageAssetSetup.Append(Property(catalogData, "items"), found);
                    return found;
                }
                if (!sourceItems.TryGetValue(id, out var source))
                    throw new InvalidOperationException("Missing source item relationship: " + id);
                using var sourceData = new SerializedObject(source);
                var item = Asset<WorldItemSO>("Item " + FileKey(id), data =>
                {
                    Property(data, "id").stringValue = id;
                    Property(data, "displayName").stringValue = Text(sourceData, "displayName");
                    Property(data, "unitMassGrams").intValue = Grams(Number(sourceData, "unitWeight"));
                    Property(data, "handling").intValue = (int)WorldItemHandling.Counted;
                });
                worldItems.Add(id, item);
                WorldPassageAssetSetup.Append(Property(catalogData, "items"), item);
                return item;
            }

            var materials = new Dictionary<string, WeaponMaterialSO>(StringComparer.Ordinal);
            foreach (var source in Sources(Legacy + "/Economy/Materials", "materialId"))
            {
                using var old = new SerializedObject(source);
                string id = Text(old, "materialId");
                var sourceItem = Item(Text(old, "itemId"));
                var material = Asset<WeaponMaterialSO>("Material " + FileKey(id), data =>
                {
                    Property(data, "id").stringValue = id;
                    Property(data, "item").objectReferenceValue = sourceItem;
                    CopyNumber(old, "damageMultiplier", data, "damage");
                    CopyNumber(old, "penetrationDefenseMultiplier", data, "penetration");
                    CopyNumber(old, "durabilityMultiplier", data, "durability");
                    CopyNumber(old, "weightMultiplier", data, "weight");
                    CopyNumber(old, "valueMultiplier", data, "value");
                });
                material.Compile();
                materials.Add(id, material);
                WorldPassageAssetSetup.Append(Property(equipmentData, "materials"), material);
            }
            if (materials.Count != 12) throw new InvalidOperationException("Expected the 12 source weapon materials.");

            var ammunition = new Dictionary<string, AmmunitionSpecSO>(StringComparer.Ordinal);
            foreach (var pair in sourceItems.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                using var old = new SerializedObject(pair.Value);
                var profile = Feature(old, "CombatAmmunitionProfileItemFeature");
                if (profile == null) continue;
                var item = Item(pair.Key);
                var round = Asset<AmmunitionSpecSO>("Ammunition " + FileKey(pair.Key), data =>
                {
                    Property(data, "item").objectReferenceValue = item;
                    Property(data, "effects").intValue = Relative(profile, "effects").intValue;
                    CopyNumber(profile, "damageMultiplier", data, "damage");
                    CopyNumber(profile, "penetrationMultiplier", data, "penetration");
                    CopyNumber(profile, "suppressionMultiplier", data, "suppression");
                    CopyNumber(profile, "statusPotency", data, "potency");
                    CopyNumber(profile, "statusTurns", data, "duration");
                    CopyNumber(profile, "targetAirborneExposure", data, "airborneExposure");
                    Property(data, "nonlethal").boolValue = Relative(profile, "nonlethal").boolValue;
                    DungeonStory.World.Editor.Legacy.LegacyWeaponParameterAuthoring.WriteOriginalAmmunitionParameters(data);
                });
                round.Compile();
                ammunition.Add(pair.Key, round);
                WorldPassageAssetSetup.Append(Property(equipmentData, "ammunition"), round);
            }
            if (ammunition.Count != 23) throw new InvalidOperationException("Expected the 23 source ammunition profiles; found " + ammunition.Count + ": " + string.Join(", ", ammunition.Keys.OrderBy(id => id, StringComparer.Ordinal)));

            int weaponCount = 0;
            foreach (var source in Sources(Legacy + "/Combat/Equipment", "verbs"))
            {
                using var old = new SerializedObject(source);
                string id = Text(old, "equipmentId");
                string key = FileKey(id);
                var oldEffects = Property(old, "effects");
                if (oldEffects.arraySize != 0) throw new InvalidOperationException("Source weapon now has unimported effects: " + id);
                var attacks = new List<WeaponAttackSO>();
                var verbs = Property(old, "verbs");
                for (int i = 0; i < verbs.arraySize; i++)
                {
                    var verb = verbs.GetArrayElementAtIndex(i);
                    WeaponAttackKind kind = verb.managedReferenceFullTypename.Split(' ').Last() switch
                    {
                        "MeleeStrikeVerb" => WeaponAttackKind.Melee,
                        "ProjectileVerb" => WeaponAttackKind.Projectile,
                        "RecoverableThrowVerb" => WeaponAttackKind.RecoverableThrow,
                        _ => throw new InvalidOperationException("Unsupported source attack: " + verb.managedReferenceFullTypename)
                    };
                    var attack = Asset<WeaponAttackSO>(key + " attack " + i, data =>
                    {
                        Property(data, "kind").intValue = (int)kind;
                        Property(data, "damageKind").intValue = Relative(verb, "damageType").intValue;
                        CopyNumber(verb, "baseDamage", data, "damage");
                        CopyNumber(verb, "penetration", data, "penetration");
                        CopyNumber(verb, "attackTime", data, "seconds");
                        CopyNumber(verb, "tracking", data, "tracking");
                        Property(data, "projectileSpeed").doubleValue = kind == WeaponAttackKind.Melee ? 0 : Numeric(Relative(verb, "projectileSpeed"));
                    });
                    attack.Compile();
                    attacks.Add(attack);
                }
                string materialId = Text(old, "defaultMaterialId");
                if (!materials.TryGetValue(materialId, out var material)) throw new InvalidOperationException("Missing weapon material: " + id + "/" + materialId);
                var rounds = new List<AmmunitionSpecSO>();
                var compatible = Property(old, "compatibleAmmunitionItemIds");
                for (int i = 0; i < compatible.arraySize; i++)
                {
                    string ammoId = compatible.GetArrayElementAtIndex(i).stringValue;
                    if (!ammunition.TryGetValue(ammoId, out var round)) throw new InvalidOperationException("Missing weapon ammunition: " + id + "/" + ammoId);
                    rounds.Add(round);
                }
                var spec = Asset<WeaponSpecSO>(key + " spec", data =>
                {
                    Property(data, "id").stringValue = id;
                    References(Property(data, "attacks"), attacks.Cast<Object>());
                    References(Property(data, "ammunition"), rounds.Cast<Object>());
                    Property(data, "defaultMaterial").objectReferenceValue = material;
                    var ranges = Property(data, "ranges");
                    var sourceRanges = Property(old, "rangeProfiles"); ranges.arraySize = sourceRanges.arraySize;
                    for (int i = 0; i < ranges.arraySize; i++)
                    {
                        var row = ranges.GetArrayElementAtIndex(i); var sourceRow = sourceRanges.GetArrayElementAtIndex(i);
                        Relative(row, "band").intValue = Relative(sourceRow, "band").intValue;
                        Relative(row, "accuracy").doubleValue = Numeric(Relative(sourceRow, "accuracyMultiplier"));
                        Relative(row, "damage").doubleValue = Numeric(Relative(sourceRow, "damageMultiplier"));
                    }
                    foreach (string field in new[] { "maximumRange", "reloadSeconds", "maximumMisfireChance", "smokeExposure" }) CopyNumber(old, field, data, field);
                    CopyNumber(old, "arcaneManaCost", data, "manaCost");
                    CopyNumber(old, "maxDurability", data, "maximumDurability");
                    Property(data, "growthBaseMultiplier").doubleValue = Property(old, "growthEquipment").boolValue ? Number(old, "growthBaseStatMultiplier") : 1;
                    Property(data, "magazineCapacity").intValue = Property(old, "magazineCapacity").intValue;
                    Property(data, "modes").intValue = (Property(old, "supportsAimed").boolValue ? 1 : 0) | (Property(old, "supportsRapid").boolValue ? 2 : 0) | (Property(old, "supportsSuppressive").boolValue ? 4 : 0);
                    Property(data, "traits").intValue = Property(old, "roleFlags").intValue;
                    Property(data, "gunpowder").boolValue = Property(old, "gunpowderWeapon").boolValue;
                    DungeonStory.World.Editor.Legacy.LegacyWeaponParameterAuthoring.WriteOriginalWeaponParameters(data);
                    DungeonStory.World.Editor.Legacy.LegacyWeaponHandlingAuthoring.WriteOriginalWeaponHandling(data);
                });
                var compiled = spec.CompileWeapon();
                spec.Compile();
                if (compiled.Id != id || compiled.Verbs.Count != attacks.Count || compiled.Ammunition.Count != rounds.Count)
                    throw new InvalidOperationException("Compiled weapon differs from imported relationships: " + id);

                EquipmentDefinitionSO definition;
                if (id == "weapon:longsword")
                {
                    definition = Require<EquipmentDefinitionSO>(Root + "/Equipment/Longsword.asset");
                    var sword = Require<WorldItemSO>(Root + "/Longsword.asset");
                    if (definition.Id != "gear:longsword" || definition.Item != sword || sword.Id != Text(old, "itemId"))
                        throw new InvalidOperationException("Existing longsword identity changed; preserve its profile and item.");
                    using var data = new SerializedObject(definition);
                    var features = Property(data, "features");
                    if (features.arraySize != 1 || features.GetArrayElementAtIndex(0).objectReferenceValue is not EquipmentPersonalWeaponFeatureSO && features.GetArrayElementAtIndex(0).objectReferenceValue != spec)
                        throw new InvalidOperationException("Longsword has custom features; review before migration.");
                    features.GetArrayElementAtIndex(0).objectReferenceValue = spec;
                    Property(data, "occupiesMounts").boolValue = true;
                    var mounts = Property(data, "mounts");
                    if (mounts.arraySize != 1 || Relative(mounts.GetArrayElementAtIndex(0), "kind").objectReferenceValue != hand)
                        throw new InvalidOperationException("Existing longsword mount relationship changed.");
                    Relative(mounts.GetArrayElementAtIndex(0), "count").intValue = Property(old, "occupiedHands").intValue;
                    Save(definition, data);
                    using var swordData = new SerializedObject(sword);
                    Property(swordData, "unitMassGrams").intValue = Grams(Number(old, "weight") * material.Compile().Weight);
                    Save(sword, swordData);
                    WorldPassageAssetSetup.Append(Property(catalogData, "items"), sword);
                }
                else
                {
                    var weaponItem = Asset<WorldItemSO>("Item " + key, data =>
                    {
                        Property(data, "id").stringValue = Text(old, "itemId");
                        Property(data, "displayName").stringValue = Text(old, "displayName");
                        Property(data, "handling").intValue = (int)WorldItemHandling.Individual;
                        Property(data, "unitMassGrams").intValue = Grams(Number(old, "weight") * material.Compile().Weight);
                    });
                    WorldPassageAssetSetup.Append(Property(catalogData, "items"), weaponItem);
                    definition = Asset<EquipmentDefinitionSO>(key + " equipment", data =>
                    {
                        Property(data, "id").stringValue = id;
                        Property(data, "label").stringValue = Text(old, "displayName");
                        Property(data, "item").objectReferenceValue = weaponItem;
                        Property(data, "layer").objectReferenceValue = layer;
                        Property(data, "occupiesMounts").boolValue = true;
                        var mounts = Property(data, "mounts"); mounts.arraySize = 1;
                        var mount = mounts.GetArrayElementAtIndex(0);
                        Relative(mount, "kind").objectReferenceValue = hand;
                        Relative(mount, "count").intValue = Property(old, "occupiedHands").intValue;
                        Relative(mount, "minimumFunction").floatValue = .25f;
                        References(Property(data, "features"), new Object[] { spec });
                    });
                }
                WorldPassageAssetSetup.Append(Property(equipmentData, "definitions"), definition);
                weaponCount++;
            }
            if (weaponCount != 31) throw new InvalidOperationException("Expected the 31 source weapons.");
            Save(equipment, equipmentData);
            Save(catalog, catalogData);
            equipment.CompileMaterials();
            equipment.CompileAmmunition();
            var registered = new HashSet<WorldItemSO>();
            var itemsField = Property(catalogData, "items");
            for (int i = 0; i < itemsField.arraySize; i++) registered.Add(itemsField.GetArrayElementAtIndex(i).objectReferenceValue as WorldItemSO);
            equipment.Compile(item =>
            {
                if (!registered.Contains(item)) throw new InvalidOperationException("Unregistered imported equipment item: " + item.name);
                using var data = new SerializedObject(item);
                if (Property(data, "handling").intValue != (int)WorldItemHandling.Individual) throw new InvalidOperationException("Imported equipment must be individual: " + item.Id);
                return item.Id;
            });
            InstallSandboxManaCapacity(catalog);
            Debug.Log("Imported and compiled 31 weapon specifications, 12 materials and 23 ammunition profiles. Source crafting, research, proficiency, lineage and module workflows remain outside this combat migration.");
        }

        private static void InstallSandboxManaCapacity(WorldContentCatalogSO catalog)
        {
            var arcane = Require<BodyCapacitySO>(Root + "/Arcane conduction.asset");
            if (arcane.Id != "capacity:arcane-conduction")
                throw new InvalidOperationException("Unexpected sandbox arcane capacity identity.");
            using var catalogData = new SerializedObject(catalog);
            var registered = Property(catalogData, "bodyPlans");
            var physiologies = new List<BodyPhysiologySO>();
            // Only these existing sandbox bodies are in this import. Capacity declarations
            // are authoritative; never grant arcane capacity to another anatomy here.
            foreach (string bodyName in new[] { "Human", "Insect" })
            {
                var body = Require<BodyPlanSO>(Root + "/" + bodyName + " body.asset");
                var physiology = Require<BodyPhysiologySO>(Root + "/" + bodyName + " physiology.asset");
                bool found = false;
                for (int i = 0; i < registered.arraySize; i++)
                    found |= registered.GetArrayElementAtIndex(i).objectReferenceValue == body;
                if (!found) throw new InvalidOperationException("Unregistered sandbox mana body: " + bodyName);
                using var bodyData = new SerializedObject(body);
                if (Property(bodyData, "physiology").objectReferenceValue != physiology)
                    throw new InvalidOperationException("Sandbox body uses another physiology: " + bodyName);
                var capacities = Property(bodyData, "capacities");
                int declarations = 0;
                for (int i = 0; i < capacities.arraySize; i++)
                    if (Relative(capacities.GetArrayElementAtIndex(i), "capacity").objectReferenceValue == arcane)
                        declarations++;
                if (declarations != 1)
                    throw new InvalidOperationException("Sandbox body must already declare arcane conduction exactly once: " + bodyName);
                using var physiologyData = new SerializedObject(physiology);
                var existing = Property(physiologyData, "manaCapacity").objectReferenceValue;
                if (existing != null && existing != arcane)
                    throw new InvalidOperationException("Sandbox physiology already uses another mana capacity: " + bodyName);
                physiologies.Add(physiology);
            }
            foreach (var physiology in physiologies)
            {
                using var data = new SerializedObject(physiology);
                Property(data, "manaCapacity").objectReferenceValue = arcane;
                Property(data, "maximumMana").doubleValue = 100;
                Property(data, "manaRecoveryPerSecond").doubleValue = 1;
                Save(physiology, data);
            }
        }

        private static Dictionary<string, Object> SourceItems()
        {
            var result = new Dictionary<string, Object>(StringComparer.Ordinal);
            // ResourceItemDefinitionSO lives under Economy/Items; GenericItemDefinitionSO
            // (including the original arrow and bolt) lives under Items/Definitions.
            // Read both through their serialized item contract, without referencing old types.
            foreach (var source in Sources(Legacy + "/Economy/Items", "itemId")
                .Concat(Sources(Legacy + "/Items/Definitions", "itemId")))
            {
                using var data = new SerializedObject(source);
                string id = Text(data, "itemId");
                if (!result.TryAdd(id, source)) throw new InvalidOperationException("Duplicate source item: " + id);
            }
            return result;
        }
        private static IEnumerable<Object> Sources(string folder, string field) => AssetDatabase.FindAssets("t:ScriptableObject", new[] { folder })
            .Select(AssetDatabase.GUIDToAssetPath).OrderBy(path => path, StringComparer.Ordinal)
            .Select(AssetDatabase.LoadMainAssetAtPath).Where(asset =>
            { using var data = new SerializedObject(asset); return data.FindProperty(field) != null; });
        private static SerializedProperty Feature(SerializedObject data, string type)
        {
            var features = Property(data, "features");
            for (int i = 0; i < features.arraySize; i++)
            {
                var entry = features.GetArrayElementAtIndex(i);
                if (entry.managedReferenceFullTypename.EndsWith(" " + type, StringComparison.Ordinal)) return entry;
            }
            return null;
        }
        private static T Asset<T>(string file, Action<SerializedObject> configure) where T : ScriptableObject
        {
            string path = Folder + "/" + file + ".asset";
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing != null && existing is not T) throw new InvalidOperationException("Unexpected generated weapon asset type: " + path);
            var asset = existing as T ?? ScriptableObject.CreateInstance<T>();
            using var data = new SerializedObject(asset);
            configure(data); data.ApplyModifiedPropertiesWithoutUndo();
            if (existing == null) AssetDatabase.CreateAsset(asset, path);
            else { EditorUtility.SetDirty(asset); AssetDatabase.SaveAssetIfDirty(asset); }
            return asset;
        }
        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int split = path.LastIndexOf('/'); string parent = path.Substring(0, split);
            EnsureFolder(parent);
            if (string.IsNullOrEmpty(AssetDatabase.CreateFolder(parent, path.Substring(split + 1)))) throw new InvalidOperationException("Could not create " + path);
        }
        private static string FileKey(string id) => id.Replace(':', '_');
        private static int Grams(double kilograms) => kilograms > 0 && double.IsFinite(kilograms) ? checked((int)Math.Round(kilograms * 1000)) : throw new InvalidOperationException("Source item has invalid mass.");
        private static T Require<T>(string path) where T : ScriptableObject => AssetDatabase.LoadAssetAtPath<T>(path) ?? throw new InvalidOperationException("Missing migration prerequisite: " + path);
        private static SerializedProperty Property(SerializedObject data, string field) => data.FindProperty(field) ?? throw new InvalidOperationException("Missing source/target field " + data.targetObject.name + "." + field);
        private static SerializedProperty Relative(SerializedProperty data, string field) => data.FindPropertyRelative(field) ?? throw new InvalidOperationException("Missing source/target field " + data.propertyPath + "." + field);
        private static string Text(SerializedObject data, string field) => Property(data, field).stringValue;
        private static double Numeric(SerializedProperty value) => value.propertyType == SerializedPropertyType.Integer ? value.intValue : value.doubleValue;
        private static double Number(SerializedObject data, string field) => Numeric(Property(data, field));
        private static void CopyNumber(SerializedObject source, string sourceField, SerializedObject target, string targetField) => Property(target, targetField).doubleValue = Number(source, sourceField);
        private static void CopyNumber(SerializedProperty source, string sourceField, SerializedObject target, string targetField) => Property(target, targetField).doubleValue = Numeric(Relative(source, sourceField));
        private static void References(SerializedProperty field, IEnumerable<Object> values)
        {
            var rows = values.ToArray(); field.arraySize = rows.Length;
            for (int i = 0; i < rows.Length; i++) field.GetArrayElementAtIndex(i).objectReferenceValue = rows[i];
        }
        private static void Save(Object asset, SerializedObject data)
        { if (data.ApplyModifiedPropertiesWithoutUndo()) AssetDatabase.SaveAssetIfDirty(asset); }
    }
}
