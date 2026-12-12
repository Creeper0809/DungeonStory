using System;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    internal static class SewageAuthoring
    {
        private const string Folder = "Assets/Settings/World/Sewage";
        private const string Shared = "Assets/Settings/World/SandboxContent/";

        [MenuItem("DungeonStory/Demo/Configure Sewage Treatment")]
        public static void CreateAssets() => EnsureAssets();

        internal static void EnsureAssets()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Sewage authoring requires an idle Editor outside Play mode.");
            var catalog = Require<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var water = Require<WorldItemSO>(Shared + "Water.asset");
            var wood = Require<WorldItemSO>(Shared + "Wood.asset");
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Settings/World", "Sewage");

            var sludge = Ensure<WorldItemSO>("Captured sludge", s =>
            {
                s.FindProperty("id").stringValue = "sewage-sludge";
                s.FindProperty("displayName").stringValue = "오수 슬러지 (오염 8)";
            });
            var treated = Ensure<FluidQualitySO>("Treated water quality", s => s.FindProperty("id").stringValue = "sewage-treated");
            var filter = Ensure<FacilityFluidIntakeSO>("Water intake", s => References(s.FindProperty("fluids"), water));
            var cleanFilter = Ensure<FacilityFluidIntakeSO>("Clean water intake", s =>
            {
                References(s.FindProperty("fluids"), water);
                s.FindProperty("limitPollution").boolValue = true;
                s.FindProperty("maximumPollutionConcentration").doubleValue = 0;
            });
            var cleanOutput = Ensure<FacilityFluidOutputSO>("Clean treatment output", s =>
                s.FindProperty("maximumPollutionConcentration").doubleValue = 0);
            var power = Ensure<FacilityPowerSO>("Treatment power", s => s.FindProperty("demand").intValue = 2);
            var discharge = Ensure<FacilityServiceDischargeSO>("Flushed wastewater", s =>
            {
                s.FindProperty("fluid").objectReferenceValue = water;
                s.FindProperty("units").intValue = 5;
                s.FindProperty("pollutionMass").floatValue = 8;
                s.FindProperty("toTank").boolValue = true;
                s.FindProperty("requiresFlushWater").boolValue = true;
                s.FindProperty("flushSourceOffset").vector2IntValue = new Vector2Int(1, -1);
            });
            var toilet = EnsureToilet(Require<FacilityBlueprintSO>(Shared + "Toilet.asset"),
                Inventory("Toilet waste tank", TransportRole.FluidSource, FacilityPortSides.None, FacilityPortSides.Forward), filter, discharge);
            var recipe = Ensure<FacilityRecipeSO>("Capture sewage pollutant", s =>
            {
                s.FindProperty("recipeKey").stringValue = "capture-sewage-pollutant";
                s.FindProperty("seconds").floatValue = 4;
                s.FindProperty("fluid").objectReferenceValue = water;
                s.FindProperty("fluidUnits").intValue = 0;
                s.FindProperty("purificationUnitsPerSecond").doubleValue = 1.25;
                s.FindProperty("capturedPollutionCapacity").doubleValue = 32;
                s.FindProperty("capturedPollutionMass").doubleValue = 8;
                s.FindProperty("treatedQuality").objectReferenceValue = treated;
                Amount(s.FindProperty("inputs"), wood, 1); Amount(s.FindProperty("outputs"), sludge, 1);
            });
            using (var data = new SerializedObject(recipe))
            {
                data.FindProperty("fluidUnits").intValue = 0;
                data.FindProperty("purificationUnitsPerSecond").doubleValue = 1.25;
                data.FindProperty("capturedPollutionCapacity").doubleValue = 32;
                if (data.ApplyModifiedPropertiesWithoutUndo()) EditorUtility.SetDirty(recipe);
            }
            var treatmentStock = Ensure<FacilityInventorySO>("Treatment stock", s =>
            {
                s.FindProperty("transport").enumValueIndex = (int)TransportRole.FluidSource;
                s.FindProperty("capacity").intValue = 24; s.FindProperty("fluidCapacity").intValue = 5;
                s.FindProperty("fluidIn").intValue = (int)FacilityPortSides.Rear;
                s.FindProperty("fluidOut").intValue = (int)FacilityPortSides.Forward;
                s.FindProperty("offersHauling").boolValue = true;
                References(s.FindProperty("allowedItems"), wood, sludge);
                Amount(s.FindProperty("replenishmentTargets"), wood, 4);
            });
            var plan = Ensure<FacilityProductionPlanSO>("Treatment plan", s =>
            {
                s.FindProperty("recipe").objectReferenceValue = recipe;
                s.FindProperty("start").intValue = 0; s.FindProperty("target").intValue = 16;
            });
            var treatment = Blueprint("Sewage treatment", "sewage-treatment", "오수 처리기", wood, 6,
                treatmentStock, filter, cleanOutput, power, recipe, plan);
            var outletTransfer = Ensure<FacilityLiquidTransferSO>("Clean outlet transfer", s =>
            {
                s.FindProperty("fluid").objectReferenceValue = water;
                s.FindProperty("outletOffset").vector2IntValue = new Vector2Int(1, -1);
                s.FindProperty("unitsPerSecond").floatValue = 20;
                s.FindProperty("terrainOutlet").boolValue = true;
                s.FindProperty("source").enumValueIndex = (int)FacilityLiquidSource.Tank;
            });
            var outlet = Blueprint("Treated water outlet", "treated-water-outlet", "처리수 배출구", wood, 2,
                Inventory("Clean outlet tank", TransportRole.FluidSink, FacilityPortSides.Rear, FacilityPortSides.None), cleanFilter, outletTransfer);
            var sandbox = Require<WorldContentCatalogSO>(Shared + "WorldCatalog.asset");
            Validate(catalog, sludge, treated, toilet, treatment, outlet);
            Validate(sandbox, sludge, treated, toilet, treatment, outlet);
            foreach (var target in new[] { catalog, sandbox })
            {
                using var data = new SerializedObject(target);
                AppendObject(data.FindProperty("items"), sludge); AppendObject(data.FindProperty("fluidQualities"), treated);
                foreach (var facility in new[] { toilet, treatment, outlet }) Append(data.FindProperty("facilities"), facility);
                if (data.ApplyModifiedPropertiesWithoutUndo()) EditorUtility.SetDirty(target);
            }
            foreach (string guid in AssetDatabase.FindAssets("t:FacilityArtCatalogSO"))
            {
                var art = AssetDatabase.LoadMainAssetAtPath(AssetDatabase.GUIDToAssetPath(guid));
                CopyArtwork(art, Require<FacilityBlueprintSO>(Shared + "Toilet.asset"), toilet);
                CopyArtwork(art, Require<FacilityBlueprintSO>("Assets/Settings/World/WaterCycle/Water purifier.asset"), treatment);
                CopyArtwork(art, Require<FacilityBlueprintSO>("Assets/Settings/World/Drainage/Drainage outlet.asset"), outlet);
            }
            AssetDatabase.SaveAssets();
        }

        private static void CopyArtwork(Object catalog, FacilityBlueprintSO source, FacilityBlueprintSO target)
        {
            using var data = new SerializedObject(catalog);
            var rows = data.FindProperty("entries"); int sourceIndex = -1;
            for (int i=0;i<rows.arraySize;i++)
            {
                var definition = rows.GetArrayElementAtIndex(i).FindPropertyRelative("definition").objectReferenceValue;
                if (definition == target) return;
                if (definition == source) sourceIndex = i;
            }
            if (sourceIndex < 0) return; // Another world's art catalogue need not contain these source facilities.
            int index = rows.arraySize++;
            CopyProperty(rows.GetArrayElementAtIndex(sourceIndex), rows.GetArrayElementAtIndex(index));
            rows.GetArrayElementAtIndex(index).FindPropertyRelative("definition").objectReferenceValue = target;
            data.ApplyModifiedPropertiesWithoutUndo(); EditorUtility.SetDirty(catalog);
        }
        private static void CopyProperty(SerializedProperty source, SerializedProperty target)
        {
            if (source.isArray && source.propertyType != SerializedPropertyType.String)
            {
                target.arraySize = source.arraySize;
                for (int i=0;i<source.arraySize;i++) CopyProperty(source.GetArrayElementAtIndex(i),target.GetArrayElementAtIndex(i));
                return;
            }
            switch (source.propertyType)
            {
                case SerializedPropertyType.Generic:
                    var child = source.Copy(); var end = source.GetEndProperty();
                    if (child.NextVisible(true)) do
                    {
                        if (SerializedProperty.EqualContents(child,end)) break;
                        CopyProperty(child,target.FindPropertyRelative(child.name));
                    } while (child.NextVisible(false));
                    break;
                case SerializedPropertyType.ObjectReference: target.objectReferenceValue = source.objectReferenceValue; break;
                case SerializedPropertyType.Integer: target.longValue = source.longValue; break;
                case SerializedPropertyType.Boolean: target.boolValue = source.boolValue; break;
                case SerializedPropertyType.Float: target.doubleValue = source.doubleValue; break;
                case SerializedPropertyType.String: target.stringValue = source.stringValue; break;
                case SerializedPropertyType.Enum: target.enumValueIndex = source.enumValueIndex; break;
                case SerializedPropertyType.Vector2: target.vector2Value = source.vector2Value; break;
                case SerializedPropertyType.Vector3: target.vector3Value = source.vector3Value; break;
                case SerializedPropertyType.Color: target.colorValue = source.colorValue; break;
                default: throw new InvalidOperationException("Unsupported artwork field: " + source.propertyPath);
            }
        }

        private static FacilityBlueprintSO EnsureToilet(FacilityBlueprintSO original, params FacilityFeatureSO[] added)
        {
            string path = Folder + "/Flush toilet.asset";
            var existing = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(path);
            if (existing) return existing;
            var result = Object.Instantiate(original); result.name = "Flush toilet";
            using (var data = new SerializedObject(result))
            {
                data.FindProperty("id").stringValue = "flush-toilet";
                data.FindProperty("displayName").stringValue = "수세식 화장실";
                var rows = data.FindProperty("features");
                for (int i = rows.arraySize - 1; i >= 0; i--)
                    if (rows.GetArrayElementAtIndex(i).objectReferenceValue is FacilityServiceDischargeSO or FacilityInventorySO or FacilityFluidIntakeSO)
                    { rows.GetArrayElementAtIndex(i).objectReferenceValue = null; rows.DeleteArrayElementAtIndex(i); }
                foreach (var feature in added) AppendObject(rows, feature);
                data.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.CreateAsset(result, path); return result;
        }
        private static void Amount(SerializedProperty rows, WorldItemSO item, int units)
        {
            rows.arraySize = 1;
            rows.GetArrayElementAtIndex(0).FindPropertyRelative("item").objectReferenceValue = item;
            rows.GetArrayElementAtIndex(0).FindPropertyRelative("units").intValue = units;
        }
        private static void AppendObject(SerializedProperty rows, Object value)
        {
            for (int i = 0; i < rows.arraySize; i++) if (rows.GetArrayElementAtIndex(i).objectReferenceValue == value) return;
            rows.arraySize++; rows.GetArrayElementAtIndex(rows.arraySize - 1).objectReferenceValue = value;
        }

        private static FacilityInventorySO Inventory(string name, TransportRole role, FacilityPortSides input, FacilityPortSides output)
            => Ensure<FacilityInventorySO>(name, s =>
            {
                s.FindProperty("transport").enumValueIndex = (int)role;
                s.FindProperty("capacity").intValue = 0;
                s.FindProperty("fluidCapacity").intValue = 100;
                s.FindProperty("fluidIn").intValue = (int)input;
                s.FindProperty("fluidOut").intValue = (int)output;
            });

        private static FacilityBlueprintSO Blueprint(string name, string id, string label, WorldItemSO wood, int cost,
            params FacilityFeatureSO[] features)
        {
            var blueprint=Ensure<FacilityBlueprintSO>(name, s => {
            s.FindProperty("id").stringValue = id;
            s.FindProperty("displayName").stringValue = label;
            s.FindProperty("buildCategory").stringValue = "급수";
            References(s.FindProperty("features"), features);
            var materials = s.FindProperty("materials");
            materials.arraySize = 1;
            var row = materials.GetArrayElementAtIndex(0);
            row.FindPropertyRelative("item").objectReferenceValue = wood;
            row.FindPropertyRelative("units").intValue = cost;
            });
            using var settings=new SerializedObject(blueprint);
            settings.FindProperty("productionStaffing").enumValueIndex=Array.Exists(features,feature=>feature is FacilityRecipeSO)?2:0;
            settings.ApplyModifiedPropertiesWithoutUndo();
            return blueprint;
        }

        private static void Validate(WorldContentCatalogSO catalog, WorldItemSO sludge, FluidQualitySO quality, params FacilityBlueprintSO[] blueprints)
        {
            var candidate = Object.Instantiate(catalog);
            try
            {
                using (var data = new SerializedObject(candidate))
                {
                    AppendObject(data.FindProperty("items"), sludge);
                    AppendObject(data.FindProperty("fluidQualities"), quality);
                    var rows = data.FindProperty("facilities");
                    foreach (var blueprint in blueprints) Append(rows, blueprint);
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                candidate.CreateWorld(4, 2, new CellData(TerrainKind.Ground, CellArea.Interior),
                    naturalEnvironment: new DungeonStory.World.Runtime.NaturalEnvironmentSetup(new DungeonStory.World.Liquids.LiquidDefinition("water"),
                        Array.Empty<DungeonStory.World.Liquids.LiquidCellVolume>(),
                        Array.Empty<DungeonStory.World.ResourceSites.ResourceSiteDefinition>(),
                        Array.Empty<DungeonStory.World.ResourceSites.ResourceSitePlacement>()));
            }
            finally { Object.DestroyImmediate(candidate); }
        }

        private static void Append(SerializedProperty rows, FacilityBlueprintSO blueprint)
        {
            for (int i = 0; i < rows.arraySize; i++)
            {
                var existing = rows.GetArrayElementAtIndex(i).objectReferenceValue as FacilityBlueprintSO;
                if (existing == blueprint) return;
                if (existing && existing.Id == blueprint.Id)
                    throw new ArgumentException("Catalog already contains a different facility with ID " + blueprint.Id);
            }
            rows.InsertArrayElementAtIndex(rows.arraySize);
            rows.GetArrayElementAtIndex(rows.arraySize - 1).objectReferenceValue = blueprint;
        }

        private static T Require<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path)
            ?? throw new InvalidOperationException("Missing sewage authoring input: " + path);

        private static T Ensure<T>(string name, Action<SerializedObject> configure) where T : ScriptableObject
        {
            string path = Folder + "/" + name + ".asset";
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing) return existing as T ?? throw new InvalidOperationException("Unexpected sewage asset type: " + path);
            var created = ScriptableObject.CreateInstance<T>();
            try
            {
                using var data = new SerializedObject(created);
                configure(data);
                data.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(created, path);
                return created;
            }
            catch { if (!AssetDatabase.Contains(created)) Object.DestroyImmediate(created); throw; }
        }

        private static void References(SerializedProperty rows, params Object[] values)
        {
            rows.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) rows.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }
    }
}
