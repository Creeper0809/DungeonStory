using System;
using System.Collections.Generic;
using System.Linq;
using DungeonStory.World.Authoring;
using DungeonStory.World.Content;
using DungeonStory.World.Presentation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static class DemoSceneAuthoring
    {
        private const string Folder = "Assets/Settings/World/Demo";
        private const string Sandbox = "Assets/Scenes/GridSandbox.unity";
        private const string Title = "Assets/Scenes/DemoTitle.unity";
        private const string Game = "Assets/Scenes/Demo.unity";

        [MenuItem("DungeonStory/Demo/Create Scenes")]
        public static void CreateAssets()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("Leave Play mode before authoring Demo scenes.");
            if (AssetDatabase.LoadAssetAtPath<SceneAsset>(Title) && AssetDatabase.LoadAssetAtPath<SceneAsset>(Game))
            {
                EnsureStorageMaterials(Require<FacilityBlueprintSO>(Folder + "/DemoStorage.asset"),
                    Require<WorldContentCatalogSO>(Folder + "/DemoCatalog.asset"));
                EnsureDemoWorldMap(Require<WorldContentCatalogSO>(Folder + "/DemoCatalog.asset"));
                UpgradeInitialRoomBounds(Require<DemoScenarioSO>(Folder + "/DemoScenario.asset"));
                EnsureNaturalResources();
                EnsureExcavationTerrain();
                EnsureStartingServices();
                EnsureUndergroundTerrain();
                AssetDatabase.SaveAssets();
                Debug.Log("Demo scenes already exist; preserving authored scenes and settings."); return;
            }
            foreach (var path in new[] { Sandbox, Title, Game })
            {
                var loaded = SceneManager.GetSceneByPath(path);
                if (loaded.IsValid() && loaded.isLoaded && loaded.isDirty)
                    throw new InvalidOperationException("Save or close the modified scene before Demo authoring: " + path);
            }
            EnsureFolder(Folder);
            var source = Require<GridDefinitionSO>("Assets/Settings/World/GridSandbox.asset");
            var grid = CopyAsset(source, Folder + "/DemoGrid.asset");
            using (var edit = new SerializedObject(grid))
            {
                Field(edit, "width").intValue = 36;
                Field(edit, "floorCount").intValue = 2;
                Field(edit, "cellsPerFloor").intValue = 3;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            using var sourceEdit = new SerializedObject(source);
            var sourceCatalog = Field(sourceEdit, "content").objectReferenceValue as WorldContentCatalogSO;
            if (!sourceCatalog) throw new InvalidOperationException("Sandbox grid requires a content catalog.");
            var catalog = CopyAsset(sourceCatalog, Folder + "/DemoCatalog.asset");
            EnsureDemoWorldMap(catalog);
            var storage = CreateStorage(catalog);
            using (var edit = new SerializedObject(grid))
            {
                Field(edit, "content").objectReferenceValue = catalog;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            var dependencies = new HashSet<string>(AssetDatabase.GetDependencies(AssetDatabase.GetAssetPath(sourceCatalog), true));
            var scenario = Asset<DemoScenarioSO>(Folder + "/DemoScenario.asset");
            ConfigureScenario(scenario, grid, catalog, dependencies, storage);
            EnsureNaturalResources();
            EnsureExcavationTerrain();
            EnsureStartingServices();
            EnsureUndergroundTerrain();
            var panel = CopyAsset(Require<PanelSettings>("Assets/Settings/World/GridSandboxPanel.asset"), Folder + "/DemoPanel.asset");
            panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            panel.referenceResolution = new Vector2Int(1280, 720);
            EditorUtility.SetDirty(panel);
            var previous = SceneManager.GetActiveScene();
            var sandbox = SceneManager.GetSceneByPath(Sandbox);
            bool openedSandbox = !sandbox.IsValid() || !sandbox.isLoaded;
            if (openedSandbox) sandbox = EditorSceneManager.OpenScene(Sandbox, OpenSceneMode.Additive);
            try
            {
                if (!EditorSceneManager.SaveScene(sandbox, Game, true)) throw new InvalidOperationException("Could not copy Demo scene.");
                var game = SceneManager.GetSceneByPath(Game);
                bool openedGame = !game.IsValid() || !game.isLoaded;
                if (openedGame) game = EditorSceneManager.OpenScene(Game, OpenSceneMode.Additive);
                try
                {
                    var hosts = Components<GridWorldBehaviour>(game).ToArray();
                    if (hosts.Length != 1) throw new InvalidOperationException("Demo requires exactly one world host.");
                    var host = hosts[0];
                    using (var edit = new SerializedObject(host))
                    {
                        Field(edit, "definition").objectReferenceValue = grid;
                        Field(edit, "deferInitialization").boolValue = true;
                        edit.ApplyModifiedPropertiesWithoutUndo();
                    }
                    var entry = host.GetComponent<DemoGameEntry>() ?? host.gameObject.AddComponent<DemoGameEntry>();
                    Bind(entry, scenario, host, "host");
                    if (!EditorSceneManager.SaveScene(game, Game)) throw new InvalidOperationException("Could not save Demo scene.");
                }
                finally { if (openedGame) EditorSceneManager.CloseScene(game, true); }
                CreateTitle(scenario, panel);
                var existing = EditorBuildSettings.scenes.Where(s => s.path != Title && s.path != Game).ToList();
                existing.Insert(0, new EditorBuildSettingsScene(Title, true));
                existing.Add(new EditorBuildSettingsScene(Game, true));
                EditorBuildSettings.scenes = existing.ToArray();
                AssetDatabase.SaveAssets();
            }
            finally
            {
                if (openedSandbox) EditorSceneManager.CloseScene(sandbox, true);
                if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
            }
            Debug.Log("Demo scenes authored: " + Title + ", " + Game);
        }

        private static void EnsureDemoWorldMap(WorldContentCatalogSO catalog)
        {
            string path = Folder + "/DemoWorldMap.asset";
            using var catalogEdit = new SerializedObject(catalog);
            var reference = Field(catalogEdit, "worldMapGeneration");
            var map = AssetDatabase.LoadAssetAtPath<WorldMapGenerationSO>(path);
            if (!map)
            {
                var source = reference.objectReferenceValue as WorldMapGenerationSO;
                if (!source) throw new InvalidOperationException("Demo requires a world map definition.");
                map = CopyAsset(source, path);
                using var edit = new SerializedObject(map);
                Field(edit, "rectangular").boolValue = true;
                Field(edit, "halfColumns").intValue = 16;
                Field(edit, "halfRows").intValue = 10;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            reference.objectReferenceValue = map;
            var campaignReference = Field(catalogEdit, "campaignScenario");
            if (campaignReference.objectReferenceValue is CampaignScenarioSO sourceCampaign)
            {
                string campaignPath = Folder + "/DemoCampaign.asset";
                var campaign = AssetDatabase.LoadAssetAtPath<CampaignScenarioSO>(campaignPath);
                if (!campaign) campaign = CopyAsset(sourceCampaign, campaignPath);
                using var edit = new SerializedObject(campaign);
                Field(edit, "map").objectReferenceValue = map;
                edit.ApplyModifiedPropertiesWithoutUndo();
                campaignReference.objectReferenceValue = campaign;
            }
            catalogEdit.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void ConfigureScenario(DemoScenarioSO scenario, GridDefinitionSO grid, Object catalog, HashSet<string> dependencies, FacilityBlueprintSO storage)
        {
            var bed = Registered<FacilityBlueprintSO>(catalog, "facilities", "Bed");
            var table = Registered<FacilityBlueprintSO>(catalog, "facilities", "CommonsTable");
            using var edit = new SerializedObject(scenario);
            Field(edit, "grid").objectReferenceValue = grid;
            Field(edit, "partyCount").intValue = 6;
            Field(edit, "bagCapacity").intValue = 12;
            Field(edit, "gameScene").stringValue = "Demo";
            var names = Field(edit, "names");
            if (Field(edit, "backgrounds").arraySize == 0)
            {
                var candidateNames = new[] { "하린", "도윤", "서아", "이안", "나린", "태오", "유리", "시온", "라온", "소하", "해솔", "연우" };
                names.arraySize = candidateNames.Length;
                for (int i = 0; i < candidateNames.Length; i++) names.GetArrayElementAtIndex(i).stringValue = candidateNames[i];
            }
            var selected = new[] {
                ("Performance/proficiency_food-production.asset", "요리"),
                ("Construction engineering.asset", "건설"),
                ("Performance/proficiency_crafting.asset", "제작"),
                ("Performance/proficiency_medicine.asset", "의학"),
                ("Performance/proficiency_scholarship.asset", "학문"),
                ("Performance/proficiency_social.asset", "사교"),
                ("Performance/proficiency_melee-combat.asset", "근접 전투"),
                ("Performance/proficiency_ranged-combat.asset", "원거리 전투"),
                ("Fieldwork.asset", "작업"),
                };
            var skills = Field(edit, "skills");
            skills.arraySize = selected.Length;
            for (int i = 0; i < selected.Length; i++)
            {
                string path = "Assets/Settings/World/SandboxContent/" + selected[i].Item1;
                if (!dependencies.Contains(path)) throw new InvalidOperationException("Demo proficiency is outside the catalog: " + path);
                var row = skills.GetArrayElementAtIndex(i);
                row.FindPropertyRelative("proficiency").objectReferenceValue = Require<WorkProficiencySO>(path);
                row.FindPropertyRelative("label").stringValue = selected[i].Item2;
                row.FindPropertyRelative("minimum").intValue = 0;
                row.FindPropertyRelative("maximum").intValue = 400;
            }
            var rooms = Field(edit, "rooms");
            rooms.arraySize = 2;
            rooms.GetArrayElementAtIndex(0).rectIntValue = new RectInt(0, 0, 20, 3);
            rooms.GetArrayElementAtIndex(1).rectIntValue = new RectInt(20, 0, 16, 3);
            var doors = Field(edit, "doors");
            doors.arraySize = 3;
            doors.GetArrayElementAtIndex(0).vector2IntValue = new Vector2Int(0, 0);
            doors.GetArrayElementAtIndex(1).vector2IntValue = new Vector2Int(20, 0);
            doors.GetArrayElementAtIndex(2).vector2IntValue = new Vector2Int(36, 0);
            var spawn = Field(edit, "spawnCells");
            spawn.arraySize = 6;
            for (int i = 0; i < 6; i++) spawn.GetArrayElementAtIndex(i).vector2IntValue = new Vector2Int(2 + i * 3, 0);
            var facilities = Field(edit, "facilities");
            facilities.arraySize = 8;
            for (int i = 0; i < 6; i++) ConfigureFacility(facilities.GetArrayElementAtIndex(i), "demo-bed-" + (i + 1), bed, new Vector2Int(1 + i * 3, 0));
            ConfigureFacility(facilities.GetArrayElementAtIndex(6), "demo-commons", table, new Vector2Int(22, 0));
            var stockRow = facilities.GetArrayElementAtIndex(7);
            ConfigureFacility(stockRow, "demo-supplies", storage, new Vector2Int(28, 0));
            var stock = stockRow.FindPropertyRelative("stock");
            var supplies = new[] { ("Ration plate", 48), ("Wood", 40), ("Water", 24) };
            stock.arraySize = supplies.Length;
            for (int i = 0; i < supplies.Length; i++)
            {
                var row = stock.GetArrayElementAtIndex(i);
                row.FindPropertyRelative("item").objectReferenceValue = Registered<WorldItemSO>(catalog, "items", supplies[i].Item1);
                row.FindPropertyRelative("count").intValue = supplies[i].Item2;
            }
            edit.ApplyModifiedPropertiesWithoutUndo();
        }

        private static FacilityBlueprintSO CreateStorage(WorldContentCatalogSO catalog)
        {
            var inventory = Asset<FacilityInventorySO>(Folder + "/DemoStorageInventory.asset");
            using (var edit = new SerializedObject(inventory))
            {
                Field(edit, "capacity").intValue = 128;
                Field(edit, "offersHauling").boolValue = true;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            var blueprint = Asset<FacilityBlueprintSO>(Folder + "/DemoStorage.asset");
            using (var edit = new SerializedObject(blueprint))
            {
                Field(edit, "id").stringValue = "demo-start-storage";
                var features = Field(edit, "features");
                features.arraySize = 1;
                features.GetArrayElementAtIndex(0).objectReferenceValue = inventory;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            EnsureStorageMaterials(blueprint, catalog);
            using (var edit = new SerializedObject(catalog))
            {
                var facilities = Field(edit, "facilities");
                bool exists = false;
                for (int i = 0; i < facilities.arraySize; i++)
                    if (facilities.GetArrayElementAtIndex(i).objectReferenceValue == blueprint) exists = true;
                if (!exists)
                {
                    int index = facilities.arraySize++;
                    facilities.GetArrayElementAtIndex(index).objectReferenceValue = blueprint;
                }
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            return blueprint;
        }

        internal static void EnsureNaturalResources()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Leave Play mode before authoring resources.");
            var scenario = Require<DemoScenarioSO>(Folder + "/DemoScenario.asset");
            using var edit = new SerializedObject(scenario);
            var resources = Field(edit, "naturalResources");
            if (resources.arraySize != 0) return; // Preserve an authored starting layout and terrain.
            using (var gridEdit = new SerializedObject(Field(edit, "grid").objectReferenceValue))
            {
                Field(gridEdit, "width").intValue = Math.Max(64, Field(gridEdit, "width").intValue);
                var regions = Field(gridEdit, "cellRegions");
                if (regions.arraySize == 0)
                {
                    regions.arraySize = 1;
                    var region = regions.GetArrayElementAtIndex(0);
                    region.FindPropertyRelative("bounds").rectIntValue = new RectInt(36, 0, 28, 6);
                    region.FindPropertyRelative("terrain").enumValueIndex = (int)DungeonStory.World.Spatial.TerrainKind.Ground;
                    region.FindPropertyRelative("area").enumValueIndex = (int)DungeonStory.World.Spatial.CellArea.Exterior;
                }
                gridEdit.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
            var catalog = Require<WorldContentCatalogSO>(Folder + "/DemoCatalog.asset");
            var wood = Registered<WorldHarvestSourceSO>(catalog, "harvestSources", "Wood logging");
            var stone = Registered<WorldHarvestSourceSO>(catalog, "harvestSources", "Stone quarrying");
            var rows = new[] { (wood, 39, 12), (stone, 41, 4), (wood, 44, 16), (stone, 47, 5), (wood, 50, 12), (wood, 54, 20), (stone, 57, 6), (wood, 60, 16) };
            resources.arraySize = rows.Length;
            for (int i = 0; i < rows.Length; i++)
            {
                var row = resources.GetArrayElementAtIndex(i);
                row.FindPropertyRelative("source").objectReferenceValue = rows[i].Item1;
                row.FindPropertyRelative("cell").vector2IntValue = new Vector2Int(rows[i].Item2, 0);
                row.FindPropertyRelative("units").intValue = rows[i].Item3;
            }
            const string forest = "Assets/Images/TINY FOREST 2.0 - ADDED WATERFALL/TINY FOREST 2.0 - ADDED WATERFALL/";
            SetGroundSprite(wood.Appearance, Require<Sprite>(forest + "TREE 1 - DAY SUMMER.png"), 3.6f);
            if (!stone.Appearance.GroundSprite)
            {
                var rock = ForestSceneryAuthoring.SmallStone();
                SetGroundSprite(stone.Appearance, rock, rock.rect.height / rock.pixelsPerUnit);
            }
            edit.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        internal static void EnsureExcavationTerrain()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Leave Play mode before authoring excavation terrain.");
            using var scenario = new SerializedObject(Require<DemoScenarioSO>(Folder + "/DemoScenario.asset"));
            var deposits = Field(scenario, "deposits");
            if (Field(scenario, "rooms").arraySize > 0 && Field(scenario, "rooms").GetArrayElementAtIndex(0).rectIntValue.yMin > 0) return;
            if (deposits.arraySize != 0) { EnsureNearExcavationAndVein(); return; }
            var grid = Field(scenario, "grid").objectReferenceValue as GridDefinitionSO;
            if (!grid || AssetDatabase.GetAssetPath(grid) != Folder + "/DemoGrid.asset")
                throw new InvalidOperationException("Excavation authoring requires the Demo grid.");
            var bounds = new RectInt(64, 0, 16, 6);
            using var gridEdit = new SerializedObject(grid);
            var regions = Field(gridEdit, "cellRegions");
            for (int i = 0; i < regions.arraySize; i++)
                if (regions.GetArrayElementAtIndex(i).FindPropertyRelative("bounds").rectIntValue.Overlaps(bounds))
                    throw new InvalidOperationException("Authored terrain already occupies the Demo excavation region.");
            var catalog = Require<WorldContentCatalogSO>(Folder + "/DemoCatalog.asset");
            var stone = Registered<WorldHarvestSourceSO>(catalog, "harvestSources", "Stone quarrying");
            var rock = ExcavationSource(stone, grid, "DemoBedrock", "demo-bedrock", "암반", null, 2);
            using (var content = new SerializedObject(catalog))
            {
                var sources = Field(content, "harvestSources");
                bool registered = false;
                for (int i = 0; i < sources.arraySize; i++) registered |= sources.GetArrayElementAtIndex(i).objectReferenceValue == rock;
                if (!registered) sources.GetArrayElementAtIndex(sources.arraySize++).objectReferenceValue = rock;
                content.ApplyModifiedPropertiesWithoutUndo();
            }
            Field(gridEdit, "width").intValue = Math.Max(80, Field(gridEdit, "width").intValue);
            var region = regions.GetArrayElementAtIndex(regions.arraySize++);
            region.FindPropertyRelative("bounds").rectIntValue = bounds;
            region.FindPropertyRelative("terrain").enumValueIndex = (int)DungeonStory.World.Spatial.TerrainKind.Ground;
            region.FindPropertyRelative("area").enumValueIndex = (int)DungeonStory.World.Spatial.CellArea.Blocked;
            gridEdit.ApplyModifiedPropertiesWithoutUndo();
            deposits.arraySize = 1;
            ConfigureDeposit(deposits.GetArrayElementAtIndex(0), rock, bounds);
            scenario.ApplyModifiedPropertiesWithoutUndo();
            EnsureNearExcavationAndVein();
            AssetDatabase.SaveAssets();
        }

        internal static void EnsureUndergroundTerrain()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Leave Play mode before authoring underground terrain.");
            const int depth = 9;
            using var scenario = new SerializedObject(Require<DemoScenarioSO>(Folder + "/DemoScenario.asset"));
            var rooms = Field(scenario, "rooms");
            if (rooms.arraySize == 0) throw new InvalidOperationException("Demo requires authored surface rooms.");
            int surface = rooms.GetArrayElementAtIndex(0).rectIntValue.yMin;
            if (surface == depth) return;
            if (surface != 0) throw new InvalidOperationException("Underground migration requires the original Demo surface layout.");
            var grid = Field(scenario, "grid").objectReferenceValue as GridDefinitionSO;
            if (!grid || AssetDatabase.GetAssetPath(grid) != Folder + "/DemoGrid.asset")
                throw new InvalidOperationException("Underground authoring requires the Demo grid.");
            var rock = Require<WorldHarvestSourceSO>(Folder + "/DemoBedrock.asset");
            var ore = Require<WorldHarvestSourceSO>(Folder + "/DemoOreVein.asset");
            using var gridEdit = new SerializedObject(grid);
            int width = Field(gridEdit, "width").intValue;
            if (width < 36) throw new InvalidOperationException("Demo underground requires the existing outdoor terrain.");
            var appearance = Field(gridEdit, "appearance").objectReferenceValue as WorldSiteArtSO;
            if (!appearance) throw new InvalidOperationException("Demo requires a landscape palette.");
            var demoArt = CopyAsset(appearance, Folder + "/DemoSiteArt.asset");
            using (var art = new SerializedObject(demoArt))
            {
                Field(art, "landscapeSurfaceRow").intValue = depth;
                art.ApplyModifiedPropertiesWithoutUndo();
            }
            Field(gridEdit, "appearance").objectReferenceValue = demoArt;
            int cellsPerFloor = Field(gridEdit, "cellsPerFloor").intValue;
            if (depth % cellsPerFloor != 0) throw new InvalidOperationException("Demo underground depth must align with its authored floors.");
            Field(gridEdit, "floorCount").intValue += depth / cellsPerFloor;
            void ShiftRect(SerializedProperty property)
            {
                var value = property.rectIntValue; value.y += depth; property.rectIntValue = value;
            }
            void ShiftCell(SerializedProperty property)
            {
                property.vector2IntValue += new Vector2Int(0, depth);
            }
            for (int i = 0; i < rooms.arraySize; i++) ShiftRect(rooms.GetArrayElementAtIndex(i));
            foreach (string name in new[] { "doors", "spawnCells" })
            {
                var rows = Field(scenario, name);
                for (int i = 0; i < rows.arraySize; i++) ShiftCell(rows.GetArrayElementAtIndex(i));
            }
            foreach (string name in new[] { "facilities", "naturalResources" })
            {
                var rows = Field(scenario, name);
                for (int i = 0; i < rows.arraySize; i++) ShiftCell(rows.GetArrayElementAtIndex(i).FindPropertyRelative("cell"));
            }
            var deposits = Field(scenario, "deposits");
            for (int i = 0; i < deposits.arraySize; i++) ShiftRect(deposits.GetArrayElementAtIndex(i).FindPropertyRelative("bounds"));
            var regions = Field(gridEdit, "cellRegions");
            for (int i = 0; i < regions.arraySize; i++) ShiftRect(regions.GetArrayElementAtIndex(i).FindPropertyRelative("bounds"));
            var underground = regions.GetArrayElementAtIndex(regions.arraySize++);
            underground.FindPropertyRelative("bounds").rectIntValue = new RectInt(0, 0, width, depth);
            underground.FindPropertyRelative("terrain").enumValueIndex = (int)DungeonStory.World.Spatial.TerrainKind.Ground;
            underground.FindPropertyRelative("area").enumValueIndex = (int)DungeonStory.World.Spatial.CellArea.Blocked;
            foreach (var bounds in new[] { new RectInt(0, 0, width, 6), new RectInt(0, 6, 34, 2), new RectInt(36, 6, width - 36, 2), new RectInt(0, 8, width, 1) })
                ConfigureDeposit(deposits.GetArrayElementAtIndex(deposits.arraySize++), rock, bounds);
            ConfigureDeposit(deposits.GetArrayElementAtIndex(deposits.arraySize++), ore, new RectInt(34, 6, 2, 2));
            gridEdit.ApplyModifiedPropertiesWithoutUndo();
            scenario.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        private static void EnsureNearExcavationAndVein()
        {
            using var scenario = new SerializedObject(Require<DemoScenarioSO>(Folder + "/DemoScenario.asset"));
            var grid = Field(scenario, "grid").objectReferenceValue as GridDefinitionSO;
            if (!grid || AssetDatabase.GetAssetPath(grid) != Folder + "/DemoGrid.asset")
                throw new InvalidOperationException("Excavation authoring requires the Demo grid.");
            var rock = Require<WorldHarvestSourceSO>(Folder + "/DemoBedrock.asset");
            var deposits = Field(scenario, "deposits");
            var near = new RectInt(37, 0, 2, 3);
            bool nearExists = false;
            int bank = -1;
            for (int i = 0; i < deposits.arraySize; i++)
            {
                var row = deposits.GetArrayElementAtIndex(i);
                var bounds = row.FindPropertyRelative("bounds").rectIntValue;
                bool isRock = row.FindPropertyRelative("source").objectReferenceValue == rock;
                using var definition = new SerializedObject(rock);
                bool unchangedUnits = row.FindPropertyRelative("units").intValue == Field(definition, "yieldUnits").intValue;
                if (bounds.Overlaps(near))
                {
                    if (bounds == near && isRock && unchangedUnits) nearExists = true;
                    else throw new InvalidOperationException("Authored deposits already occupy the nearby excavation region.");
                }
                if (bounds == new RectInt(64, 0, 16, 6) && isRock && unchangedUnits) bank = i;
            }
            if (!nearExists)
            {
                using var gridEdit = new SerializedObject(grid);
                var regions = Field(gridEdit, "cellRegions");
                bool terrainExists = false;
                for (int i = 0; i < regions.arraySize; i++)
                {
                    var region = regions.GetArrayElementAtIndex(i);
                    var bounds = region.FindPropertyRelative("bounds").rectIntValue;
                    if (!bounds.Overlaps(near)) continue;
                    var area = region.FindPropertyRelative("area").enumValueIndex;
                    var terrain = region.FindPropertyRelative("terrain").enumValueIndex;
                    if (bounds == near && area == (int)DungeonStory.World.Spatial.CellArea.Blocked && terrain == (int)DungeonStory.World.Spatial.TerrainKind.Ground)
                        terrainExists = true;
                    else if (bounds != new RectInt(36, 0, 28, 6) || area != (int)DungeonStory.World.Spatial.CellArea.Exterior || terrain != (int)DungeonStory.World.Spatial.TerrainKind.Ground)
                        throw new InvalidOperationException("Authored terrain already occupies the nearby excavation region.");
                }
                if (!terrainExists)
                {
                    var region = regions.GetArrayElementAtIndex(regions.arraySize++);
                    region.FindPropertyRelative("bounds").rectIntValue = near;
                    region.FindPropertyRelative("terrain").enumValueIndex = (int)DungeonStory.World.Spatial.TerrainKind.Ground;
                    region.FindPropertyRelative("area").enumValueIndex = (int)DungeonStory.World.Spatial.CellArea.Blocked;
                    gridEdit.ApplyModifiedPropertiesWithoutUndo();
                }
                ConfigureDeposit(deposits.GetArrayElementAtIndex(deposits.arraySize++), rock, near);
            }
            if (bank >= 0)
            {
                var catalog = Require<WorldContentCatalogSO>(Folder + "/DemoCatalog.asset");
                var ore = Registered<WorldItemSO>(catalog, "items", "Ore");
                if (ore.Id != "ore") throw new InvalidOperationException("Demo vein requires the registered raw ore item.");
                var stone = Registered<WorldHarvestSourceSO>(catalog, "harvestSources", "Stone quarrying");
                var vein = ExcavationSource(stone, grid, "DemoOreVein", "demo-ore-vein", "광맥", ore, 3);
                using (var content = new SerializedObject(catalog))
                {
                    var sources = Field(content, "harvestSources");
                    bool registered = false;
                    for (int i = 0; i < sources.arraySize; i++) registered |= sources.GetArrayElementAtIndex(i).objectReferenceValue == vein;
                    if (!registered) sources.GetArrayElementAtIndex(sources.arraySize++).objectReferenceValue = vein;
                    content.ApplyModifiedPropertiesWithoutUndo();
                }
                ConfigureDeposit(deposits.GetArrayElementAtIndex(bank), rock, new RectInt(64, 0, 8, 6));
                foreach (var bounds in new[] { new RectInt(72, 0, 8, 2), new RectInt(74, 2, 6, 4), new RectInt(72, 4, 2, 2) })
                    ConfigureDeposit(deposits.GetArrayElementAtIndex(deposits.arraySize++), rock, bounds);
                ConfigureDeposit(deposits.GetArrayElementAtIndex(deposits.arraySize++), vein, new RectInt(72, 2, 2, 2));
            }
            scenario.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        private static void ConfigureDeposit(SerializedProperty row, WorldHarvestSourceSO source, RectInt bounds)
        {
            row.FindPropertyRelative("source").objectReferenceValue = source;
            row.FindPropertyRelative("bounds").rectIntValue = bounds;
            using var definition = new SerializedObject(source);
            row.FindPropertyRelative("units").intValue = Field(definition, "yieldUnits").intValue;
        }

        private static WorldHarvestSourceSO ExcavationSource(WorldHarvestSourceSO original, GridDefinitionSO grid,
            string file, string id, string label, WorldItemSO item, float seconds)
        {
            string path = Folder + "/" + file + ".asset";
            var source = AssetDatabase.LoadAssetAtPath<WorldHarvestSourceSO>(path);
            if (source) return source;
            source = CopyAsset(original, path);
            var profile = AssetDatabase.LoadAssetAtPath<WorldSymbolProfileSO>(Folder + "/" + file + "Appearance.asset");
            if (!profile)
            {
                profile = CopyAsset(original.Appearance, Folder + "/" + file + "Appearance.asset");
                using var appearance = new SerializedObject(profile);
                using var definition = new SerializedObject(grid);
                var palette = WorldSiteArtSO.Resolve(Field(definition, "appearance").objectReferenceValue as WorldSiteArtSO);
                Field(appearance, "groundSprite").objectReferenceValue = palette.Soil.sprite;
                Field(appearance, "groundHeight").floatValue = 1;
                if (item && item.Appearance)
                {
                    Field(appearance, "groundSprite").objectReferenceValue = item.Appearance.GroundSprite;
                    Field(appearance, "color").colorValue = item.Appearance.Color;
                    Field(appearance, "accent").colorValue = item.Appearance.Accent;
                }
                appearance.ApplyModifiedPropertiesWithoutUndo();
            }
            source.name = label;
            using var edit = new SerializedObject(source);
            Field(edit, "id").stringValue = id;
            Field(edit, "yieldUnits").intValue = 2;
            Field(edit, "workSeconds").floatValue = seconds;
            Field(edit, "excavatesTerrain").boolValue = true;
            Field(edit, "appearance").objectReferenceValue = profile;
            if (item) Field(edit, "item").objectReferenceValue = item;
            edit.ApplyModifiedPropertiesWithoutUndo();
            return source;
        }

        internal static void EnsureStartingServices()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) throw new InvalidOperationException("Leave Play mode before authoring services.");
            var catalog = Require<WorldContentCatalogSO>(Folder + "/DemoCatalog.asset");
            var original = Registered<FacilityBlueprintSO>(catalog, "facilities", "CommonsTable");
            using var scenario = new SerializedObject(Require<DemoScenarioSO>(Folder + "/DemoScenario.asset"));
            var facilities = Field(scenario, "facilities");
            SerializedProperty tableRow = null, supplyRow = null;
            for (int i = 0; i < facilities.arraySize; i++)
            {
                var row = facilities.GetArrayElementAtIndex(i);
                if (row.FindPropertyRelative("id").stringValue == "demo-commons") tableRow = row;
                if (row.FindPropertyRelative("id").stringValue == "demo-supplies") supplyRow = row;
            }
            if (tableRow == null || supplyRow == null || tableRow.FindPropertyRelative("definition").objectReferenceValue != original) return;
            var ration = Registered<WorldItemSO>(catalog, "items", "Ration plate");
            var drink = Registered<WorldItemSO>(catalog, "items", "Drinking water");
            var inventory = AssetDatabase.LoadAssetAtPath<FacilityInventorySO>(Folder + "/DemoCommonsInventory.asset");
            if (!inventory)
            {
                inventory = CopyAsset(Require<FacilityInventorySO>("Assets/Settings/World/SandboxContent/DiningInventory.asset"), Folder + "/DemoCommonsInventory.asset");
                using var stock = new SerializedObject(inventory);
                var targets = Field(stock, "replenishmentTargets"); targets.arraySize = 2;
                for (int i = 0; i < 2; i++)
                {
                    targets.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue = i == 0 ? ration : drink;
                    targets.GetArrayElementAtIndex(i).FindPropertyRelative("units").intValue = 12;
                }
                stock.ApplyModifiedPropertiesWithoutUndo();
            }
            var table = AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>(Folder + "/DemoCommons.asset");
            if (!table)
            {
                table = CopyAsset(original, Folder + "/DemoCommons.asset");
                using var blueprint = new SerializedObject(table);
                Field(blueprint, "id").stringValue = "demo-commons-table";
                var features = Field(blueprint, "features");
                for (int i = 0; i < features.arraySize; i++)
                    if (features.GetArrayElementAtIndex(i).objectReferenceValue is FacilityInventorySO)
                        features.GetArrayElementAtIndex(i).objectReferenceValue = inventory;
                blueprint.ApplyModifiedPropertiesWithoutUndo();
            }
            using (var edit = new SerializedObject(catalog))
            {
                var entries = Field(edit, "facilities");
                bool exists = false;
                for (int i = 0; i < entries.arraySize; i++) exists |= entries.GetArrayElementAtIndex(i).objectReferenceValue == table;
                if (!exists) entries.GetArrayElementAtIndex(entries.arraySize++).objectReferenceValue = table;
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            tableRow.FindPropertyRelative("definition").objectReferenceValue = table;
            var supplies = supplyRow.FindPropertyRelative("stock");
            var water = Registered<WorldItemSO>(catalog, "items", "Water");
            for (int i = 0; i < supplies.arraySize; i++)
                if (supplies.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue == water)
                    supplies.GetArrayElementAtIndex(i).FindPropertyRelative("item").objectReferenceValue = drink;
            scenario.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.SaveAssets();
        }

        private static void SetGroundSprite(WorldSymbolProfileSO profile, Sprite sprite, float height)
        {
            using var edit = new SerializedObject(profile);
            if (Field(edit, "groundSprite").objectReferenceValue) return;
            Field(edit, "groundSprite").objectReferenceValue = sprite;
            Field(edit, "groundHeight").floatValue = height;
            edit.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void EnsureStorageMaterials(FacilityBlueprintSO blueprint, WorldContentCatalogSO catalog)
        {
            using var edit = new SerializedObject(blueprint);
            var materials = Field(edit, "materials");
            if (materials.arraySize != 0) return;
            materials.arraySize = 1;
            var material = materials.GetArrayElementAtIndex(0);
            material.FindPropertyRelative("item").objectReferenceValue = Registered<WorldItemSO>(catalog, "items", "Wood");
            material.FindPropertyRelative("units").intValue = 4;
            edit.ApplyModifiedPropertiesWithoutUndo();
        }

        // Upgrade only the initial generated layout; preserve subsequent designer edits.
        private static void UpgradeInitialRoomBounds(DemoScenarioSO scenario)
        {
            using var edit = new SerializedObject(scenario);
            var rooms = Field(edit, "rooms"); var doors = Field(edit, "doors");
            if (rooms.arraySize != 2 || doors.arraySize != 3 ||
                rooms.GetArrayElementAtIndex(0).rectIntValue != new RectInt(2, 0, 14, 3) ||
                rooms.GetArrayElementAtIndex(1).rectIntValue != new RectInt(16, 0, 16, 3)) return;
            rooms.GetArrayElementAtIndex(0).rectIntValue = new RectInt(0, 0, 16, 3);
            rooms.GetArrayElementAtIndex(1).rectIntValue = new RectInt(16, 0, 20, 3);
            doors.GetArrayElementAtIndex(0).vector2IntValue = new Vector2Int(0, 0);
            doors.GetArrayElementAtIndex(2).vector2IntValue = new Vector2Int(36, 0);
            edit.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void ConfigureFacility(SerializedProperty row, string id, FacilityBlueprintSO definition, Vector2Int cell)
        {
            using var shape = new SerializedObject(definition);
            var cells = Field(shape, "cells");
            if (cells.arraySize == 0) throw new InvalidOperationException("Empty Demo facility footprint: " + definition.name);
            for (int i = 0; i < cells.arraySize; i++)
            {
                var actual = cell + cells.GetArrayElementAtIndex(i).vector2IntValue;
                if (actual.x < 0 || actual.x >= 36 || actual.y < 0 || actual.y >= 6)
                    throw new InvalidOperationException("Demo facility footprint exceeds grid: " + id);
            }
            row.FindPropertyRelative("id").stringValue = id;
            row.FindPropertyRelative("definition").objectReferenceValue = definition;
            row.FindPropertyRelative("cell").vector2IntValue = cell;
            row.FindPropertyRelative("stock").arraySize = 0;
        }

        private static void CreateTitle(DemoScenarioSO scenario, PanelSettings panel)
        {
            var scene = SceneManager.GetSceneByPath(Title);
            bool opened = !scene.IsValid() || !scene.isLoaded;
            if (opened) scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                foreach (var root in scene.GetRootGameObjects()) Object.DestroyImmediate(root);
                var cameraObject = new GameObject("Title Camera", typeof(Camera), typeof(AudioListener));
                SceneManager.MoveGameObjectToScene(cameraObject, scene);
                var camera = cameraObject.GetComponent<Camera>();
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(.04f, .08f, .06f);
                camera.orthographic = true;
                cameraObject.tag = "MainCamera";
                var ui = new GameObject("Demo Front End", typeof(UIDocument), typeof(DemoStartFlow));
                SceneManager.MoveGameObjectToScene(ui, scene);
                var document = ui.GetComponent<UIDocument>();
                document.panelSettings = panel;
                document.visualTreeAsset = Require<VisualTreeAsset>("Assets/Scripts/World/Presentation/DemoFrontEnd.uxml");
                Bind(ui.GetComponent<DemoStartFlow>(), scenario, document, "document");
                if (!EditorSceneManager.SaveScene(scene, Title)) throw new InvalidOperationException("Could not save Demo title scene.");
            }
            finally { if (opened) EditorSceneManager.CloseScene(scene, true); }
        }

        private static void Bind(Object target, DemoScenarioSO scenario, Object other, string field)
        {
            using var edit = new SerializedObject(target);
            Field(edit, "scenario").objectReferenceValue = scenario;
            Field(edit, field).objectReferenceValue = other;
            edit.ApplyModifiedPropertiesWithoutUndo();
        }

        private static T Registered<T>(Object catalog, string field, string name) where T : Object
        {
            using var edit = new SerializedObject(catalog);
            var entries = Field(edit, field);
            for (int i = 0; i < entries.arraySize; i++)
                if (entries.GetArrayElementAtIndex(i).objectReferenceValue is T value && value.name == name) return value;
            throw new InvalidOperationException("Catalog does not register " + typeof(T).Name + ": " + name);
        }

        private static SerializedProperty Field(SerializedObject edit, string name) => edit.FindProperty(name)
            ?? throw new InvalidOperationException("Missing serialized authoring field: " + edit.targetObject.GetType().Name + "." + name);
        private static IEnumerable<T> Components<T>(Scene scene) where T : Component => scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true));
        private static T Require<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path)
            ?? throw new InvalidOperationException("Missing Demo authoring source: " + path);
        private static T Asset<T>(string path) where T : ScriptableObject
        {
            var asset = AssetDatabase.LoadAssetAtPath<T>(path);
            if (asset) return asset;
            asset = ScriptableObject.CreateInstance<T>();
            AssetDatabase.CreateAsset(asset, path);
            return asset;
        }
        private static T CopyAsset<T>(T source, string path) where T : Object
        {
            var target = AssetDatabase.LoadAssetAtPath<T>(path);
            if (!target)
            {
                if (!AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(source), path)) throw new InvalidOperationException("Could not copy " + path);
                target = Require<T>(path);
            }
            else EditorUtility.CopySerialized(source, target);
            EditorUtility.SetDirty(target);
            return target;
        }
        private static void EnsureFolder(string path)
        {
            var parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            if (!AssetDatabase.IsValidFolder(parent)) EnsureFolder(parent);
            if (!AssetDatabase.IsValidFolder(path)) AssetDatabase.CreateFolder(parent, System.IO.Path.GetFileName(path));
        }
    }
}
