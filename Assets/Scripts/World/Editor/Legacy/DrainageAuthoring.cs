using System;
using DungeonStory.World.Content;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    internal static class DrainageAuthoring
    {
        private const string Folder = "Assets/Settings/World/Drainage";
        private const string Shared = "Assets/Settings/World/SandboxContent/";

        [MenuItem("DungeonStory/Demo/Configure Drainage")]
        public static void CreateAssets() => EnsureAssets();

        internal static void EnsureAssets()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
                throw new InvalidOperationException("Drainage authoring requires an idle Editor outside Play mode.");
            var catalog = Require<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var water = Require<WorldItemSO>(Shared + "Water.asset");
            var wood = Require<WorldItemSO>(Shared + "Wood.asset");
            if (!AssetDatabase.IsValidFolder(Folder)) AssetDatabase.CreateFolder("Assets/Settings/World", "Drainage");

            var filter = Ensure<FacilityFluidIntakeSO>("Water intake", s => References(s.FindProperty("fluids"), water));
            var power = Ensure<FacilityPowerSO>("Pump power", s => s.FindProperty("demand").intValue = 1);
            var levels = Ensure<FacilityDrainageControlSO>("Pump levels", s =>
            {
                s.FindProperty("startDepth").doubleValue = .6;
                s.FindProperty("stopDepth").doubleValue = .2;
            });
            var pumpTransfer = Ensure<FacilityLiquidTransferSO>("Pump transfer", s =>
            {
                s.FindProperty("fluid").objectReferenceValue = water;
                s.FindProperty("sourceOffset").vector2IntValue = new Vector2Int(1, -1);
                s.FindProperty("unitsPerSecond").floatValue = 20;
                s.FindProperty("source").enumValueIndex = (int)FacilityLiquidSource.Terrain;
            });
            var outletTransfer = Ensure<FacilityLiquidTransferSO>("Outlet transfer", s =>
            {
                s.FindProperty("fluid").objectReferenceValue = water;
                s.FindProperty("outletOffset").vector2IntValue = new Vector2Int(1, -1);
                s.FindProperty("unitsPerSecond").floatValue = 20;
                s.FindProperty("terrainOutlet").boolValue = true;
                s.FindProperty("source").enumValueIndex = (int)FacilityLiquidSource.Tank;
            });
            var pumpInventory = Inventory("Pump tank", TransportRole.FluidSource, FacilityPortSides.None, FacilityPortSides.Forward);
            var outletInventory = Inventory("Outlet tank", TransportRole.FluidSink, FacilityPortSides.Rear, FacilityPortSides.None);
            var pump = Blueprint("Drainage pump", "drainage-pump", "배수펌프", wood, 4,
                pumpInventory, filter, power, pumpTransfer, levels);
            var outlet = Blueprint("Drainage outlet", "drainage-outlet", "배출구", wood, 2,
                outletInventory, filter, outletTransfer);

            var sandbox = Require<WorldContentCatalogSO>(Shared + "WorldCatalog.asset");
            Validate(catalog, pump, outlet);
            Validate(sandbox, pump, outlet);
            foreach (var target in new[] { catalog, sandbox })
            {
                using var data = new SerializedObject(target);
                var rows = data.FindProperty("facilities");
                Append(rows, pump);
                Append(rows, outlet);
                if (data.ApplyModifiedPropertiesWithoutUndo()) EditorUtility.SetDirty(target);
            }
            AssetDatabase.SaveAssets();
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
            params FacilityFeatureSO[] features) => Ensure<FacilityBlueprintSO>(name, s =>
        {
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

        private static void Validate(WorldContentCatalogSO catalog, params FacilityBlueprintSO[] blueprints)
        {
            var candidate = Object.Instantiate(catalog);
            try
            {
                using (var data = new SerializedObject(candidate))
                {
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
            ?? throw new InvalidOperationException("Missing drainage authoring input: " + path);

        private static T Ensure<T>(string name, Action<SerializedObject> configure) where T : ScriptableObject
        {
            string path = Folder + "/" + name + ".asset";
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing) return existing as T ?? throw new InvalidOperationException("Unexpected drainage asset type: " + path);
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
