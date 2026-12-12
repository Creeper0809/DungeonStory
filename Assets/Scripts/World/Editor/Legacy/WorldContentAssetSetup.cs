using System;
using System.IO;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static class WorldContentAssetSetup
    {
        public const string Folder = "Assets/Settings/World/SandboxContent";
        public const string GridAsset = "Assets/Settings/World/GridSandbox.asset";

        [MenuItem("DungeonStory/World/Install Sandbox Content")]
        public static void GenerateAndVerify()
        {
            if (!AssetDatabase.IsValidFolder(Folder))
                AssetDatabase.CreateFolder("Assets/Settings/World", "SandboxContent");
            var mineral = Tag("Mineral", "#mineral");
            var food = Tag("Food", "#food");
            var harvest = Tag("Harvestable", "#harvestable");
            var wood = Item("Wood", "wood", harvest);
            var stone = Item("Stone", "stone", harvest);
            var ore = Item("Ore", "ore", 2000, mineral);
            var ingot = Item("Ingot", "ingot", mineral);
            var slag = Item("Slag", "slag", mineral);
            var straw = Item("GrassStraw", "resource:grass-straw", 250, harvest);
            var ration = Item("PreservedFood", "survival:preserved_food", food);
            var water = Item("Water", "water");
            var sword = Asset<WorldItemSO>("Longsword", o =>
            {
                String(o, "id", "equipment-item:weapon:longsword");
                Int(o, "unitMassGrams", 1800);
                Enum(o, "handling", WorldItemHandling.Individual);
            });
            var spring = Asset<FluidOriginSO>("Spring", o => String(o, "id", "spring"));
            var reclaimed = Asset<FluidOriginSO>("Reclaimed", o => String(o, "id", "reclaimed"));
            var clean = Asset<FluidQualitySO>("CleanWater", o => String(o, "id", "clean"));
            var contaminated = Asset<FluidQualitySO>("ContaminatedWater", o => String(o, "id", "contaminated"));
            var heat = Channel("RoomHeat", EnvironmentChannels.Temperature);
            var light = Channel("RoomLight", EnvironmentChannels.Light);
            var smoke = Channel("Smoke", EnvironmentChannels.Smoke);
            var fumes = Asset<EnvironmentChannelSO>("MetalFumes", o =>
            {
                String(o, "id", "gas.metal-fumes"); String(o, "displayName", "Metal fumes");
                o.FindProperty("registerGas").boolValue = true;
                o.FindProperty("overlay").colorValue = new Color(.64f, .78f, .37f);
                o.FindProperty("airQualityPenalty").floatValue = 1.5f;
            });
            var shelf = Asset<FacilityInventorySO>("DiningInventory", o =>
            {
                Enum(o, "transport", TransportRole.Storage); Int(o, "capacity", 24);
                Int(o, "beltIn", (int)FacilityPortSides.All);
            });
            var seats = Asset<FacilitySeatsSO>("SixSeats", o => Int(o, "count", 6));
            var intake = Asset<FacilityInventorySO>("KilnInventory", o =>
            {
                Enum(o, "transport", TransportRole.Processor); Int(o, "capacity", 16);
                Int(o, "beltIn", (int)FacilityPortSides.Rear); Int(o, "beltOut", (int)FacilityPortSides.Forward);
                References(o, "allowedItems", ore, wood, ingot, slag);
            });
            var consumer = Asset<FacilityPowerSO>("MachinePower", o =>
            {
                Int(o, "ports", (int)FacilityPortSides.All); Int(o, "demand", 2);
            });
            var recipe = Asset<FacilityRecipeSO>("SmeltingRecipe", o =>
            {
                o.FindProperty("seconds").floatValue = 2;
                Amounts(o, "inputs", (ore, 2), (wood, 1)); Amounts(o, "outputs", (ingot, 1), (slag, 1));
            });
            var activeHeat = Emission("OperatingHeat", heat, 5, 0, FacilityEmissionTrigger.Operating);
            var activeFumes = Emission("OperatingFumes", fumes, 4, 0, FacilityEmissionTrigger.Operating);
            var poweredLight = Emission("PoweredAreaLight", light, 80, 2, FacilityEmissionTrigger.Powered);
            var table = Asset<FacilityBlueprintSO>("CommonsTable", o =>
            {
                String(o, "id", "commons-table"); Cells(o, Vector2Int.zero, Vector2Int.right, Vector2Int.right * 2);
                o.FindProperty("buildSeconds").floatValue = 2; Amounts(o, "materials", (wood, 4));
                References(o, "features", shelf, seats, Legacy.LegacyFacilityServiceAuthoring.RequireOrCreateDining());
            });
            var kiln = Asset<FacilityBlueprintSO>("SmeltingKiln", o =>
            {
                String(o, "id", "smelting-kiln"); Cells(o, Vector2Int.zero, Vector2Int.right);
                o.FindProperty("buildSeconds").floatValue = 3; Amounts(o, "materials", (stone, 3), (wood, 2));
                References(o, "features", intake, consumer, recipe, activeHeat, activeFumes);
            });
            var lamp = Asset<FacilityBlueprintSO>("AreaLamp", o =>
            {
                String(o, "id", "area-lamp"); Cells(o, Vector2Int.zero);
                Amounts(o, "materials", (stone, 1)); References(o, "features", consumer, poweredLight);
            });
            var firebox = Asset<FacilityInventorySO>("Firebox", o =>
            {
                Enum(o, "transport", TransportRole.Storage); Int(o, "capacity", 6);
                Int(o, "beltIn", (int)FacilityPortSides.Rear); References(o, "allowedItems", wood);
            });
            var generator = Asset<FacilityPowerSO>("WoodGeneration", o =>
            {
                Int(o, "ports", (int)FacilityPortSides.All); Int(o, "generation", 6);
                o.FindProperty("fuel").objectReferenceValue = wood;
                o.FindProperty("secondsPerFuel").floatValue = 5;
            });
            var furnace = Asset<FacilityBlueprintSO>("WoodGenerator", o =>
            {
                String(o, "id", "wood-generator"); Cells(o, Vector2Int.zero);
                Amounts(o, "materials", (stone, 3), (wood, 1)); References(o, "features", firebox, generator);
            });
            var grass = Asset<WorldHarvestSourceSO>("GrassGathering", o =>
            {
                String(o, "id", "source:grass"); o.FindProperty("item").objectReferenceValue = straw;
                Int(o, "yieldUnits", 4); o.FindProperty("workSeconds").floatValue = 4;
            });
            var tank = Asset<FacilityInventorySO>("SupplyTank", o =>
            {
                Enum(o, "transport", TransportRole.FluidSink); Int(o, "fluidCapacity", 32); Int(o, "capacity", 0);
                Int(o, "fluidIn", (int)FacilityPortSides.All);
            });
            var intakeRules = Asset<FacilityFluidIntakeSO>("PotableSpringIntake", o =>
            {
                References(o, "fluids", water); References(o, "origins", spring); References(o, "qualities", clean);
            });
            var drinkingTank = Asset<FacilityBlueprintSO>("DrinkingTank", o =>
            {
                String(o, "id", "drinking-tank"); Cells(o, Vector2Int.zero);
                Amounts(o, "materials", (stone, 2)); References(o, "features", tank, intakeRules);
            });
            var catalog = Asset<WorldContentCatalogSO>("WorldCatalog", o =>
            {
                References(o, "tags", mineral, food, harvest);
                References(o, "items", wood, stone, ore, ingot, slag, straw, ration, water, sword);
                References(o, "fluidOrigins", spring, reclaimed); References(o, "fluidQualities", clean, contaminated);
                References(o, "channels", heat, light, smoke, fumes); References(o, "harvestSources", grass);
                References(o, "facilities", table, kiln, lamp, furnace, drinkingTank);
            });
            // Compile every relation before attaching the pack to the existing scene definition.
            catalog.CreateWorld(12, 3, new CellData(TerrainKind.Ground, CellArea.Interior));
            var grid = AssetDatabase.LoadAssetAtPath<GridDefinitionSO>(GridAsset);
            if (grid == null) throw new InvalidOperationException($"Missing scene grid definition {GridAsset}.");
            using (var edit = new SerializedObject(grid))
            {
                var field = edit.FindProperty("content");
                if (field.objectReferenceValue != null && field.objectReferenceValue != catalog)
                    throw new InvalidOperationException("The sandbox grid already uses a different content catalog.");
                if (field.objectReferenceValue == null)
                {
                    field.objectReferenceValue = catalog;
                    edit.ApplyModifiedPropertiesWithoutUndo();
                    AssetDatabase.SaveAssetIfDirty(grid);
                }
            }
            grid.CreateWorld();
            Debug.Log($"Sandbox world content verified at {Folder}.");
        }

        private static WorldTagSO Tag(string file, string id) => Asset<WorldTagSO>(file, o => String(o, "id", id));
        private static EnvironmentChannelSO Channel(string file, string id) => Asset<EnvironmentChannelSO>(file, o => String(o, "id", id));
        private static WorldItemSO Item(string file, string id, params WorldTagSO[] tags) => Item(file, id, 1000, tags);
        private static WorldItemSO Item(string file, string id, int unitMassGrams, params WorldTagSO[] tags) => Asset<WorldItemSO>(file, o =>
        {
            String(o, "id", id); Int(o, "unitMassGrams", unitMassGrams); References(o, "tags", tags);
        });
        private static FacilityEmissionSO Emission(string file, EnvironmentChannelSO channel, float strength, int radius,
            FacilityEmissionTrigger trigger) => Asset<FacilityEmissionSO>(file, o =>
        {
            o.FindProperty("channel").objectReferenceValue = channel;
            o.FindProperty("strength").floatValue = strength; Int(o, "radius", radius); Enum(o, "trigger", trigger);
        });

        internal static T Asset<T>(string file, Action<SerializedObject> initialize) where T : ScriptableObject
        {
            string path = Folder + "/" + file + ".asset";
            var existing = AssetDatabase.LoadMainAssetAtPath(path);
            if (existing != null || File.Exists(path))
                return existing as T ?? throw new InvalidOperationException($"Expected {typeof(T).Name} at {path}.");
            var asset = ScriptableObject.CreateInstance<T>();
            asset.name = file;
            try
            {
                using var edit = new SerializedObject(asset);
                initialize(edit);
                edit.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(asset, path);
                AssetDatabase.SaveAssetIfDirty(asset);
                return asset;
            }
            catch
            {
                if (!AssetDatabase.Contains(asset)) Object.DestroyImmediate(asset);
                throw;
            }
        }
        private static void String(SerializedObject o, string name, string value) => o.FindProperty(name).stringValue = value;
        private static void Int(SerializedObject o, string name, int value) => o.FindProperty(name).intValue = value;
        private static void Enum<T>(SerializedObject o, string name, T value) where T : System.Enum
            => Int(o, name, Convert.ToInt32(value));
        private static void Cells(SerializedObject o, params Vector2Int[] cells)
        {
            var list = o.FindProperty("cells"); list.arraySize = cells.Length;
            for (int i = 0; i < cells.Length; i++) list.GetArrayElementAtIndex(i).vector2IntValue = cells[i];
        }
        private static void References(SerializedObject o, string name, params Object[] values)
        {
            var list = o.FindProperty(name); list.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }
        internal static void Amounts(SerializedObject o, string name, params (WorldItemSO item, int count)[] values)
        {
            var list = o.FindProperty(name); list.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
            {
                var row = list.GetArrayElementAtIndex(i);
                row.FindPropertyRelative("item").objectReferenceValue = values[i].item;
                row.FindPropertyRelative("units").intValue = values[i].count;
            }
        }
    }
}
