using System;
using System.Collections.Generic;
using DungeonStory.World.Content;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    internal static class WorldFireAssetSetup
    {
        private const string Root = "Assets/Settings/World/SandboxContent";
        private const string Folder = Root + "/Fire";

        internal static void EnsureAssets()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(Root + "/WorldCatalog.asset")
                ?? throw new InvalidOperationException("Missing world catalog for fire content.");
            using var catalogData = new SerializedObject(catalog);
            var connection = Property(catalogData, "fireResponse");
            var items = Property(catalogData, "items");
            var water = FindWater(items);
            WorldItemSO wood = null;
            for (int i = 0; i < items.arraySize; i++)
                if (items.GetArrayElementAtIndex(i).objectReferenceValue is WorldItemSO item && item.Id == "wood") wood = item;
            if (wood == null) throw new InvalidOperationException("Missing wood construction material.");
            var kitchens = FindKitchens(Property(catalogData, "facilities"));
            if (!AssetDatabase.IsValidFolder(Folder) && string.IsNullOrEmpty(AssetDatabase.CreateFolder(Root, "Fire")))
                throw new InvalidOperationException("Could not create fire content folder: " + Folder);

            var material = Asset<CombustionProfileSO>("Wood combustion", data =>
            {
                Property(data, "id").stringValue = "fire-material:wood";
                Property(data, "fuel").doubleValue = 200;
                Property(data, "burnPerSecond").doubleValue = .1;
                Property(data, "ignitionDose").doubleValue = 1;
                Property(data, "heatPerFuel").floatValue = 50;
                Property(data, "smokePerFuel").floatValue = .2f;
                Property(data, "suppressionPerUnit").doubleValue = .25;
            });
            material.Compile();
            var combustible = Asset<FacilityCombustibleSO>("Combustible kitchen", data =>
            {
                Property(data, "material").objectReferenceValue = material;
                Property(data, "localCell").vector2IntValue = Vector2Int.zero;
                Property(data, "operatingExposurePerSecond").doubleValue = .0001;
            });
            using (var data = new SerializedObject(combustible))
            {
                var assigned = Property(data, "material").objectReferenceValue as CombustionProfileSO;
                if (assigned == null) throw new InvalidOperationException("Missing combustion material on " + combustible.name);
                assigned.Compile();
            }
            var response = Asset<FireResponseWorkSO>("Fire response work", data =>
            {
                var allowed = Property(data, "allowedItems"); allowed.arraySize = 1;
                allowed.GetArrayElementAtIndex(0).objectReferenceValue = water;
                Property(data, "carryUnits").intValue = 6;
                Property(data, "burstSeconds").floatValue = .5f;
            });
            using (var data = new SerializedObject(response))
            {
                if (Property(data, "water").objectReferenceValue)
                    throw new InvalidOperationException("Legacy fire supplies require explicit migration.");
                var allowed = Property(data, "allowedItems");
                var keys = new List<string>();
                for (int i = 0; i < allowed.arraySize; i++)
                {
                    var item = allowed.GetArrayElementAtIndex(i).objectReferenceValue as WorldItemSO;
                    bool itemRegistered = false;
                    for (int j = 0; j < items.arraySize; j++)
                        itemRegistered |= item && items.GetArrayElementAtIndex(j).objectReferenceValue == item;
                    if (!itemRegistered) throw new InvalidOperationException("Unregistered firefighting supply item.");
                    keys.Add(item.Id);
                }
                _ = new DungeonStory.World.Fire.Work.FireWorkDefinition(keys, Property(data, "carryUnits").intValue,
                    Property(data, "burstSeconds").floatValue);
            }

            var durability = Asset<FacilityDurabilitySO>("Facility durability", data =>
            {
                Property(data, "capacity").doubleValue = 100;
                Property(data, "fireDamagePerFuel").doubleValue = 1;
            });
            var sprinkler = Asset<FacilitySprinklerSO>("Water sprinkler", data =>
            {
                Property(data, "fluid").objectReferenceValue = water;
                Property(data, "width").intValue = 5; Property(data, "height").intValue = 3;
                Property(data, "units").intValue = 1; Property(data, "period").doubleValue = .5;
            });
            var sprinklerTank = Asset<FacilityInventorySO>("Sprinkler tank", data =>
            {
                Property(data, "transport").intValue = (int)Industry.TransportRole.FluidSink;
                Property(data, "capacity").intValue = 0; Property(data, "fluidCapacity").intValue = 16;
                Property(data, "fluidIn").intValue = (int)FacilityPortSides.All;
            });
            var sprinklerPower = Asset<FacilityPowerSO>("Sprinkler power", data =>
            {
                Property(data, "ports").intValue = (int)FacilityPortSides.All;
                Property(data, "generation").intValue = 0; Property(data, "demand").intValue = 2;
            });
            var head = Asset<FacilityBlueprintSO>("Water sprinkler head", data =>
            {
                Property(data, "id").stringValue = "water-sprinkler";
                SetFeatures(data, sprinklerTank, sprinklerPower, sprinkler, durability);
            });
            var furniture = Asset<FacilityCombustibleSO>("Combustible furniture", data =>
            {
                Property(data, "material").objectReferenceValue = material;
                Property(data, "localCell").vector2IntValue = Vector2Int.zero;
                Property(data, "operatingExposurePerSecond").doubleValue = 0;
            });
            var cabinetStock = Asset<FacilityInventorySO>("Wooden cabinet stock", data =>
            {
                Property(data, "transport").intValue = (int)Industry.TransportRole.Storage;
                Property(data, "capacity").intValue = 16; Property(data, "offersHauling").boolValue = true;
            });
            var cabinet = Asset<FacilityBlueprintSO>("Wooden cabinet", data =>
            {
                Property(data, "id").stringValue = "wooden-fire-cabinet";
                SetFeatures(data, cabinetStock, furniture, durability);
            });
            var registered = Property(catalogData, "facilities");
            EnsureMaterials(head, wood); EnsureMaterials(cabinet, wood);
            RegisterFacility(registered, head); RegisterFacility(registered, cabinet);

            foreach (var kitchen in kitchens)
            {
                using var data = new SerializedObject(kitchen);
                var features = Property(data, "features");
                bool present = false;
                for (int i = 0; i < features.arraySize; i++)
                    present |= features.GetArrayElementAtIndex(i).objectReferenceValue is FacilityCombustibleSO;
                if (!present)
                {
                    features.arraySize++;
                    features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = combustible;
                }
                bool durable = false;
                for (int i = 0; i < features.arraySize; i++) durable |= features.GetArrayElementAtIndex(i).objectReferenceValue is FacilityDurabilitySO;
                if (!durable)
                {
                    features.arraySize++;
                    features.GetArrayElementAtIndex(features.arraySize - 1).objectReferenceValue = durability;
                }
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            if (connection.objectReferenceValue == null) connection.objectReferenceValue = response;
            catalogData.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        private static WorldItemSO FindWater(SerializedProperty items)
        {
            WorldItemSO water = null;
            for (int i = 0; i < items.arraySize; i++)
            {
                if (items.GetArrayElementAtIndex(i).objectReferenceValue is not WorldItemSO item || item.Id != "water") continue;
                if (water != null) throw new InvalidOperationException("Repeated water item in world catalog.");
                using var data = new SerializedObject(item);
                if (Property(data, "handling").intValue != (int)WorldItemHandling.Counted)
                    throw new InvalidOperationException("Firefighting water must use counted stock: " + item.name);
                water = item;
            }
            return water ?? throw new InvalidOperationException("Missing registered water item in world catalog.");
        }

        private static void SetFeatures(SerializedObject data, params FacilityFeatureSO[] values)
        {
            var features = Property(data, "features"); features.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) features.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }
        private static void EnsureMaterials(FacilityBlueprintSO facility, WorldItemSO wood)
        {
            using var data = new SerializedObject(facility);
            var materials = Property(data, "materials");
            if (materials.arraySize > 0) return;
            materials.arraySize = 1;
            materials.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = wood;
            materials.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = 2;
            data.ApplyModifiedPropertiesWithoutUndo();
        }
        private static void RegisterFacility(SerializedProperty list, FacilityBlueprintSO facility)
        {
            for (int i = 0; i < list.arraySize; i++) if (list.GetArrayElementAtIndex(i).objectReferenceValue == facility) return;
            list.arraySize++; list.GetArrayElementAtIndex(list.arraySize - 1).objectReferenceValue = facility;
        }

        private static List<FacilityBlueprintSO> FindKitchens(SerializedProperty facilities)
        {
            var kitchens = new List<FacilityBlueprintSO>();
            FacilityBlueprintSO ordinary = null, buffet = null;
            for (int i = 0; i < facilities.arraySize; i++)
            {
                if (facilities.GetArrayElementAtIndex(i).objectReferenceValue is not FacilityBlueprintSO facility)
                    throw new InvalidOperationException("Missing registered facility in world catalog.");
                using var data = new SerializedObject(facility);
                var features = Property(data, "features");
                for (int j = 0; j < features.arraySize; j++)
                    if (features.GetArrayElementAtIndex(j).objectReferenceValue is FacilityKitchenSO kitchen)
                    {
                        if (kitchens.Count < 2 && !kitchens.Contains(facility)) kitchens.Add(facility);
                        using var kitchenData = new SerializedObject(kitchen);
                        var targets = Property(kitchenData, "servingTargets");
                        bool hasTarget = false;
                        for (int k = 0; k < targets.arraySize; k++)
                        {
                            var portions = targets.GetArrayElementAtIndex(k).FindPropertyRelative("portions")
                                ?? throw new InvalidOperationException("Missing buffet serving target on " + kitchen.name);
                            hasTarget |= portions.intValue > 0;
                        }
                        if (hasTarget) buffet ??= facility;
                        else ordinary ??= facility;
                        break;
                    }
            }
            if (kitchens.Count == 0) throw new InvalidOperationException("Missing kitchen facilities for fire content.");
            if (ordinary != null && buffet != null)
                return ordinary == buffet ? new List<FacilityBlueprintSO> { ordinary } : new List<FacilityBlueprintSO> { ordinary, buffet };
            Debug.LogWarning("Fire content could not find both an ordinary kitchen and a stocked buffet; using the first two registered kitchens.");
            return kitchens;
        }

        private static T Asset<T>(string name, Action<SerializedObject> configure) where T : ScriptableObject
        {
            string path = Folder + "/" + name + ".asset";
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing != null)
                return existing as T ?? throw new InvalidOperationException("Unexpected fire content asset type: " + path);
            var asset = ScriptableObject.CreateInstance<T>();
            asset.name = name;
            using (var data = new SerializedObject(asset))
            {
                configure(data);
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }

        private static SerializedProperty Property(SerializedObject data, string name) =>
            data.FindProperty(name) ?? throw new InvalidOperationException("Missing fire authoring property: " + data.targetObject.name + "/" + name);
    }
}
