using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using DungeonStory.World.Content;
using DungeonStory.World.Cultivation;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool CultivationOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CULTIVATION") == "1";
        private static IEnumerator cultivationCapture;
        private static double cultivationGameTime;
        private static readonly string[] Growers = { "재배 담당 가람", "재배 담당 나래" };
        private const string CultivationFrames = "cultivation-frames";
        private static void BeginCultivationCapture()
        {
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_PRESERVATION_SIZE") == "1")
            { CapturePreservationStorageSizes(); Finish(true, "PRESERVATION_STORAGE=PASS actual lot JSON sizes, mergeable batches and restored age error."); return; }
            cultivationCapture = CaptureCultivation(); phase = 1770;
        }
        private static void AdvanceCultivationCapture()
        {
            if (cultivationCapture.MoveNext()) nextFrame = Time.frameCount + 2;
            else Finish(true, "CULTIVATION=PASS actual authored crops, UI, hauling, sowing, pipe watering, harvest, food cooling/outage/disposal and reload.");
        }

        private static GridWorld CultivationWorld(int width, bool knownCultivars = true)
        {
            cultivationGameTime = 0;
            const string folder = "Assets/Settings/World/SandboxContent/";
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            var routine = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(folder + "Daily resident routine.asset"));
            try
            {
                using (var r = new SerializedObject(routine))
                {
                    var needs = r.FindProperty("needs");
                    for (int i = 0; i < needs.arraySize; i++)
                    {
                        var row = needs.GetArrayElementAtIndex(i);
                        row.FindPropertyRelative("initialSatisfaction").floatValue = Mathf.Lerp(row.FindPropertyRelative("minimum").floatValue, row.FindPropertyRelative("maximum").floatValue, .9f);
                        row.FindPropertyRelative("perSecond").floatValue = row.FindPropertyRelative("workPerSecond").floatValue = 0;
                    }
                    r.FindProperty("workSeconds").floatValue = 10000; r.FindProperty("freeSeconds").floatValue = 0; r.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var c = new SerializedObject(catalog)) { c.FindProperty("residentRoutine").objectReferenceValue = routine; c.ApplyModifiedPropertiesWithoutUndo(); }
                var world = catalog.CreateWorld(width, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
                if (knownCultivars)
                    foreach (var site in world.Crops.Definitions) foreach (var slot in site.Slots) foreach (var crop in slot.Crops)
                        if (crop.RequiredResearch != null && !world.Research.HasKnowledge(crop.RequiredResearch))
                            Assert.That(world.Research.TryGrantUnlock("qa:crop-environment:" + crop.RequiredResearch, crop.RequiredResearch, out _), Is.True);
                for (int i = 0; i < Growers.Length; i++)
                {
                    Assert.That(world.Construction.Workforce.TryAdd(Growers[i], new CellCoord(i, 0), 6), Is.True);
                    Assert.That(world.Residents.TryEnroll(Growers[i]), Is.True);
                    foreach (var kind in ResidentWorkKinds.Supported)
                        Assert.That(world.Residents.TrySetWorkPriority(Growers[i], kind,
                            kind == ResidentWorkKinds.Construction ? 1 : kind == ResidentWorkKinds.Hauling ? 2 : kind == ResidentWorkKinds.Cultivation ? 3 : 0), Is.True);
                }
                return world;
            }
            finally { Object.DestroyImmediate(catalog); Object.DestroyImmediate(routine); }
        }
        private static GridWorld CultivationReload(GridWorld world)
        {
            var save = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out string reason), Is.True, reason);
            return loaded;
        }
        private static void CultivationTick(GridWorld world, double seconds, EnvironmentStepInputs inputs)
        { for (double left = seconds; left > 1e-9; left -= .25) world.Tick(Math.Min(.25, left), inputs); cultivationGameTime += seconds; }
        private static void CultivationCamera(float left, float right)
        {
            var camera = host.WorldCamera;
            var a = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(left, -.3f));
            var b = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(right, 1.6f));
            camera.rect = new Rect(0, 0, 1, 1); camera.aspect = 2560f / 1440;
            camera.orthographicSize = Mathf.Max(1.4f, Mathf.Abs(b.y - a.y) * .6f, Mathf.Abs(b.x - a.x) / (2 * camera.aspect) + .3f);
            camera.transform.position = (a + b) * .5f - camera.transform.forward * 20;
        }
        private static void CultivationShot(string file, bool ui)
        {
            RenderPipeline.SubmitRenderRequest(host.WorldCamera, new RenderPipeline.StandardRequest { destination = renderTarget });
            if (ui) CaptureUi(file); else { RenderOffscreenPanels(); CaptureDiningRoom(file); }
        }
        private static void SubmitCultivation(Button button)
        { using (var evt = NavigationSubmitEvent.GetPooled()) { evt.target = button; button.SendEvent(evt); } }

        [Serializable] private sealed class QuantizedFoodRows { public Inventory.SavedStockLot[] food; }
        [Serializable] private sealed class ExactFoodRow { public long id; public string item; public int units; public bool spoiled; public double remaining; }
        [Serializable] private sealed class ExactFoodRows { public ExactFoodRow[] food; }
        private static void CapturePreservationStorageSizes()
        {
            const string item = "storage-food";
            Inventory.StockLifecycle Life()
            {
                var life = new Inventory.StockLifecycle();
                Assert.That(life.TryRegisterDefinition(item, new Inventory.PerishabilityDefinition("storage-life", 1000, new Inventory.TemperatureAgeRate(20, 1))), Is.True);
                life.ObserveClimate("room", 20); return life;
            }
            var rows = new List<string> { "actualLots\tphysicalUnits\texactAgeJsonBytes\tquantizedAgeJsonBytes\tmergeableLots\tmergeableJsonBytes\tmaxRestoredFractionError" };
            foreach (int count in new[] { 64, 512 })
            {
                var life = Life(); var stock = new Inventory.StockInventory(count * 2); life.Bind(stock, "room");
                for (int i = 0; i < count; i++) { Assert.That(stock.TryAdd(item, 2), Is.True); life.Advance(.17321); }
                Assert.That(stock.LotCount, Is.EqualTo(count));
                var exact = new ExactFoodRows { food = new ExactFoodRow[count] };
                for (int i = 0; i < count; i++)
                { var lot = stock.ReadLot(i); exact.food[i] = new ExactFoodRow { id = lot.Id, item = lot.Item, units = lot.Units, spoiled = lot.Spoiled, remaining = lot.RemainingFraction }; }
                string json = JsonUtility.ToJson(new QuantizedFoodRows { food = stock.CaptureLots() });
                var saved = JsonUtility.FromJson<QuantizedFoodRows>(json);
                var loaded = Inventory.StockInventory.FromSavedStock(count * 2, Array.Empty<Inventory.InventoryStack>(), food: saved.food);
                var loadedLife = Life(); loadedLife.BindRestored(loaded, "room", saved.food);
                double error = 0;
                Assert.That(loaded.Count(item), Is.EqualTo(count * 2));
                for (int i = 0; i < count; i++)
                {
                    var lot = loaded.ReadLot(i); Assert.That(lot.Id, Is.EqualTo(exact.food[i].id));
                    Assert.That(lot.Spoiled, Is.EqualTo(exact.food[i].spoiled));
                    error = Math.Max(error, Math.Abs(lot.RemainingFraction - exact.food[i].remaining));
                }
                Assert.That(error, Is.LessThanOrEqualTo(.001));
                var mergeLife = Life(); var merged = new Inventory.StockInventory(count * 2); mergeLife.Bind(merged, "room");
                for (int i = 0; i < count; i++) Assert.That(merged.TryAdd(item, 2), Is.True);
                Assert.That(merged.LotCount, Is.EqualTo(1)); Assert.That(merged.Count(item), Is.EqualTo(count * 2));
                rows.Add($"{count}\t{count * 2}\t{Encoding.UTF8.GetByteCount(JsonUtility.ToJson(exact))}\t{Encoding.UTF8.GetByteCount(json)}\t{merged.LotCount}\t{Encoding.UTF8.GetByteCount(JsonUtility.ToJson(new QuantizedFoodRows { food = merged.CaptureLots() }))}\t{error.ToString("R", CultureInfo.InvariantCulture)}");
            }
            var edgeLife = Life(); var edge = new Inventory.StockInventory(1); edgeLife.Bind(edge, "room");
            Assert.That(edge.TryAdd(item, 1), Is.True); edgeLife.Advance(999.9999);
            var fresh = edge.CaptureLots(); Assert.That(fresh[0].spoiled, Is.False); Assert.That(fresh[0].remaining, Is.EqualTo(1));
            var freshLoaded = Inventory.StockInventory.FromSavedStock(1, Array.Empty<Inventory.InventoryStack>(), food: fresh);
            var freshLife = Life(); freshLife.BindRestored(freshLoaded, "room", fresh); Assert.That(freshLoaded.UsableCount(item), Is.EqualTo(1));
            edgeLife.Advance(1); var spoiled = edge.CaptureLots();
            Assert.That(spoiled[0].spoiled, Is.True); Assert.That(spoiled[0].remaining, Is.Zero);
            var spoiledLoaded = Inventory.StockInventory.FromSavedStock(1, Array.Empty<Inventory.InventoryStack>(), food: spoiled);
            var spoiledLife = Life(); spoiledLife.BindRestored(spoiledLoaded, "room", spoiled); Assert.That(spoiledLoaded.SpoiledCount(item), Is.EqualTo(1));
            File.WriteAllLines(EvidencePath("preservation-storage-size.tsv"), rows);
            File.WriteAllText(EvidencePath("preservation-storage-size.txt"), "PASS Inventory food-lot JSON portion only; same ID/count/spoilage after restore; fraction error <=0.001. Exact/quantized rows share the same actual batches. Mergeable case creates all batches at the same game time and differs from the aged-batch case; it measures permitted grouping, not interchangeable game state. Near-expiry live food stays live; already spoiled food stays spoiled.\n");
        }
        private static IEnumerable SelectCultivationFacility(CellCoord cell)
        {
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            for (int i = 0; i < 4; i++) yield return null;
            if (!root.Q("toolbar").ClassListContains("industry-active"))
            { SelectTool("facility-panel"); yield return null; }
            Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(cell)), Is.True);
            SelectTool("facility-inspect");
            for (int i = 0; i < 4; i++) yield return null;
        }
        private static IEnumerator CaptureCultivation()
        {
            host.SetSimulationSpeed(0);
            var camera = host.WorldCamera; var document = host.GetComponent<UIDocument>(); var root = document.rootVisualElement;
            capturedPanel = document.panelSettings; previousUiTarget = capturedPanel.targetTexture;
            renderTarget = uiTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32);
            Assert.That(renderTarget.Create(), Is.True); camera.targetTexture = renderTarget; capturedPanel.targetTexture = uiTarget;
            var banner = new Label { name = "cultivation-proof", enableRichText = false };
            banner.AddToClassList("toolbar"); banner.style.top = 12; banner.style.bottom = StyleKeyword.Auto;
            banner.style.left = 12; banner.style.right = 12; banner.style.fontSize = 24; root.Add(banner);
            var rows = new List<string> { "frame\tphase\tgameTime\tleftStage\tleftHarvest\trightStage\trightHarvest\tpipeFluid\tcold\twarm\tremoved\tdisposed" };
            Directory.CreateDirectory(EvidencePath(CultivationFrames)); int frame = 0;
            try
            {
                var world = CultivationWorld(24);
                var lights = new EnvironmentStepInputs(20, 0).WithSources(new[]
                {
                    new EnvironmentSource(new CellCoord(11, 0), EnvironmentChannels.Light, 100, 3, "qa-grow-light"),
                    new EnvironmentSource(new CellCoord(18, 0), EnvironmentChannels.Light, 100, 3, "qa-pipe-light")
                });
                Assert.That(world.Construction.TryAddSupply("grow-stock", new CellCoord(2, 0), 160, out string reason), Is.True, reason);
                foreach (var item in new[] { ("wood", 40), ("raw-water", 40), ("seed:mushroom-spores", 12), ("seed:grain", 16) })
                    Assert.That(world.Construction.TryDepositSupply("grow-stock", item.Item1, item.Item2), Is.True);
                Assert.That(world.Construction.TryStart("farm-dark", "mushroom-bed", new CellCoord(4, 0), 0, out reason), Is.True, reason);
                Assert.That(world.Construction.TryStart("farm-light", "soil-planter", new CellCoord(10, 0), 0, out reason), Is.True, reason);
                Assert.That(world.Construction.TryStart("farm-pipe", "irrigated-planter", new CellCoord(17, 0), 0, out reason), Is.True, reason);
                Assert.That(world.Facilities.TryPlaceForSetup("pipe-source", "source-tank", new CellCoord(16, 0), 0, out reason), Is.True, reason);
                Assert.That(world.Facilities.TryFillFluid("pipe-source", "water", 48), Is.True);
                host.ReplaceWorld(world, host.Coordinates); host.SetEnvironmentInputs(lights); CultivationCamera(0, 21);
                root.Q("toolbar").style.display = DisplayStyle.None;
                for (int i = 0; i < 140 && !new[] { "farm-dark", "farm-light", "farm-pipe" }.All(world.Facilities.Contains); i++)
                {
                    CultivationTick(world, 1, lights);
                    if (i % 4 != 0) continue;
                    banner.text = "주민이 실제 자재를 나르고 재배대를 시공합니다 · 검증용 욕구 고정";
                    yield return null; yield return null;
                    CultivationShot(Path.Combine(CultivationFrames, $"{++frame:D3}.png"), false);
                }
                Assert.That(new[] { "farm-dark", "farm-light", "farm-pipe" }.All(world.Facilities.Contains), Is.True, "Residents must complete the three real construction sites.");
                root.Q("toolbar").style.display = DisplayStyle.Flex; CultivationCamera(2, 9);
                foreach (var step in SelectCultivationFacility(new CellCoord(4, 0))) yield return step;
                var settings = root.Q("cultivation-settings");
                Assert.That(settings.resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None));
                root.Q<DropdownField>("cultivation-slot").value = "slot-1";
                // Authoring uses stable IDs: read the real permitted definition instead of relying on a display name.
                var dark = world.Crops.Definitions.Single(d => d.FacilityDefinition == "mushroom-bed").Slots[0].Crops[0].Id;
                root.Q<Toggle>("cultivation-check-slot-2").value = true;
                root.Q<DropdownField>("cultivation-crop").value = dark;
                root.Q<Toggle>("cultivation-repeat").value = false;
                SubmitCultivation(root.Q<Button>("cultivation-apply"));
                Assert.That(world.Crops.TryRead("farm-dark", "slot-1", out var darkPlot), Is.True);
                Assert.That(darkPlot.SelectedCrop, Is.EqualTo(dark)); Assert.That(darkPlot.Repeat, Is.False);
                Assert.That(world.Crops.TryRead("farm-dark", "slot-2", out var secondPlot) && secondPlot.SelectedCrop == dark && !secondPlot.Repeat, Is.True);
                Assert.That(world.Crops.TryRead("farm-dark", "slot-3", out var thirdPlot) && thirdPlot.SelectedCrop == null, Is.True);
                banner.text = "재배 UI: 선택한 2칸에 한 번 파종 · 선택하지 않은 3번 칸은 유지";
                for (int i = 0; i < 4; i++) yield return null;
                double uiReadAt = EditorApplication.timeSinceStartup + .25;
                while (EditorApplication.timeSinceStartup < uiReadAt) yield return null;
                var checkedMark = root.Q<Toggle>("cultivation-check-slot-2").Q(className: "unity-toggle__checkmark");
                var uncheckedMark = root.Q<Toggle>("cultivation-check-slot-3").Q(className: "unity-toggle__checkmark");
                Assert.That(checkedMark.resolvedStyle.width, Is.GreaterThanOrEqualTo(18));
                Assert.That(checkedMark.resolvedStyle.backgroundColor, Is.Not.EqualTo(uncheckedMark.resolvedStyle.backgroundColor));
                CultivationShot("cultivation-settings.png", true);
                foreach (var farm in new[] { ("farm-dark", "mushroom-bed"), ("farm-light", "soil-planter"), ("farm-pipe", "irrigated-planter") })
                {
                    var site = world.Crops.Definitions.Single(d => d.FacilityDefinition == farm.Item2);
                    foreach (var slot in site.Slots)
                        Assert.That(world.Crops.TrySelectCrop(farm.Item1, slot.Key, slot.Crops[0].Id, out reason, false), Is.True, reason);
                }
                root.Q("toolbar").style.display = DisplayStyle.None; CultivationCamera(2, 21);
                bool reloaded = false;
                for (int i = 0; i < 400; i++)
                {
                    CultivationTick(world, 2, lights);
                    world.Crops.TryRead("farm-dark", "slot-1", out darkPlot);
                    world.Crops.TryRead("farm-light", "slot-1", out var bright);
                    world.Crops.TryRead("farm-pipe", "slot-1", out var piped);
                    if (!reloaded && darkPlot.GrowingCrop != null)
                    { world = CultivationReload(world); host.ReplaceWorld(world, host.Coordinates); host.SetEnvironmentInputs(lights); reloaded = true; }
                    if (i % 4 == 0 || darkPlot.Harvests > 0 && bright.Harvests > 0)
                    {
                        world.Facilities.TryGetSnapshot("farm-pipe", out var pipe);
                        banner.text = $"실제 성장·관수·수확 / 저장 복원 {reloaded}\n버섯 {darkPlot.Stage ?? "파종 준비"} · 수확 {darkPlot.Harvests}회 | 곡물 {bright.Stage ?? "파종 준비"} · 수확 {bright.Harvests}회 | 배관수 {pipe.FluidUnits}";
                        yield return null; yield return null;
                        CultivationShot(Path.Combine(CultivationFrames, $"{++frame:D3}.png"), false);
                        rows.Add($"{frame}\tfarming\t{cultivationGameTime:F1}\t{darkPlot.Stage}\t{darkPlot.Harvests}\t{bright.Stage}\t{bright.Harvests}\t{pipe.FluidUnits}\t\t\t\t");
                    }
                    if (darkPlot.Harvests > 0 && bright.Harvests > 0 && piped.Harvests > 0) break;
                }
                Assert.That(reloaded, Is.True);
                Assert.That(world.Crops.TryRead("farm-dark", "slot-1", out darkPlot) && darkPlot.Harvests > 0, Is.True);
                Assert.That(world.Crops.TryRead("farm-light", "slot-1", out var done) && done.Harvests > 0, Is.True);
                Assert.That(world.Crops.TryRead("farm-pipe", "slot-1", out done) && done.Harvests > 0, Is.True, "Pipe source, transport and automatic water consumption must all operate.");
                CultivationShot("cultivation-harvest.png", false);
                foreach (var step in CaptureCultivationFoodChain(world, lights, root, banner, value => frame = value, frame)) yield return step;
                foreach (var step in CaptureGroundHarvest(root, banner, value => frame = value, frame)) yield return step;
                foreach (var step in CaptureCropStress(root, banner, value => frame = value, frame)) yield return step;
                foreach (var step in CaptureCoolingPresentation(root, banner, rows, value => frame = value, frame)) yield return step;
                File.WriteAllLines(EvidencePath("cultivation-trace.tsv"), rows);
                File.WriteAllText(EvidencePath("cultivation-ui.txt"), "PASS actual authored content, resident-built 3 farms, crop selection/once via UI, real mixed hauling, seed/water/pipe consumption, growth/harvest, mid-growth JSON; cooling UI, actual temperature/food age/outage/reload/waste delivery.\n");
            }
            finally { root.Remove(banner); root.Q("toolbar").style.display = DisplayStyle.Flex; uiTarget = null; }
        }

        private static IEnumerable CaptureCultivationFoodChain(GridWorld world, EnvironmentStepInputs inputs, VisualElement root, Label banner, Action<int> setFrame, int frame)
        {
            var edges = new List<BoundaryEdit>();
            foreach (int x in new[] { 7, 9, 24 })
                edges.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Vertical), new CellBoundary(x == 24 ? BoundaryKind.Wall : BoundaryKind.OpenDoor)));
            for (int x = 7; x < 24; x++)
                edges.Add(new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            Assert.That(world.TryChangeBoundaries(edges, out _, out _), Is.True);
            foreach (var place in new[] { ("harvest-cold-store", "warehouse", 7), ("harvest-cooler", "room-cooler", 9),
                ("harvest-wire-1", "wire", 10), ("harvest-wire-2", "wire", 11), ("harvest-wire-3", "wire", 12),
                ("harvest-generator", "generator", 13), ("harvest-kitchen", "buffet-counter", 14), ("harvest-table", "table", 22) })
                Assert.That(world.Facilities.TryPlaceForSetup(place.Item1, place.Item2, new CellCoord(place.Item3, 0), 0, out string reason), Is.True, reason);
            foreach (var demand in new[] { ("food:cave-mushroom", 2), ("food:grain", 3) })
                Assert.That(world.Facilities.TryRequestStock("harvest-cold-store", demand.Item1, demand.Item2), Is.True);
            root.Q("toolbar").style.display = DisplayStyle.None; CultivationCamera(2, 23);
            for (int i = 0; i < 180; i++)
            {
                CultivationTick(world, 1, inputs);
                world.Facilities.TryGetSnapshot("harvest-cold-store", out var stock);
                if (i % 3 == 0)
                {
                    banner.text = $"방금 수확한 작물을 공통 운반으로 냉장 창고에 입고\n버섯 {stock.Inventory.Count("food:cave-mushroom")}/2 · 곡물 {stock.Inventory.Count("food:grain")}/3";
                    yield return null; yield return null; CultivationShot(Path.Combine(CultivationFrames, $"{++frame:D3}.png"), false);
                }
                if (stock.Inventory.Count("food:cave-mushroom") >= 2 && stock.Inventory.Count("food:grain") >= 3) break;
            }
            Assert.That(world.Facilities.TryGetSnapshot("harvest-cold-store", out var harvested), Is.True);
            Assert.That(harvested.Inventory.Count("food:cave-mushroom"), Is.GreaterThanOrEqualTo(2));
            Assert.That(harvested.Inventory.Count("food:grain"), Is.GreaterThanOrEqualTo(3));
            // Finish this hauling phase before closing the cold-room doors. Later cooking reopens ordinary access.
            foreach (var person in Growers) foreach (var kind in ResidentWorkKinds.Supported)
                Assert.That(world.Residents.TrySetWorkPriority(person, kind, 0), Is.True);
            CultivationTick(world, 30, inputs);
            foreach (int x in new[] { 7, 9 })
                Assert.That(world.TryChangeBoundary(new BoundaryCoord(x, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.ClosedDoor), out _, out _), Is.True);
            for (int i = 0; i < 400; i++)
            {
                CultivationTick(world, .25, inputs); world.Facilities.TryGetSnapshot("harvest-cooler", out var cooler);
                if (cooler.Cooling.Value.IntakeTemperature <= 4) break;
            }
            Assert.That(world.Facilities.TryGetSnapshot("harvest-cooler", out var cooled) && cooled.Cooling.Value.IntakeTemperature <= 4, Is.True);
            var lots = new List<Inventory.StockLotSnapshot>();
            for (int i = 0; world.Facilities.TryReadFoodLot("harvest-cold-store", i, out var lot); i++) lots.Add(lot);
            Assert.That(lots.Count, Is.GreaterThanOrEqualTo(2));
            world = CultivationReload(world); host.ReplaceWorld(world, host.Coordinates); host.SetEnvironmentInputs(inputs);
            for (int i = 0; i < lots.Count; i++)
            {
                Assert.That(world.Facilities.TryReadFoodLot("harvest-cold-store", i, out var restored), Is.True);
                Assert.That(restored.Id, Is.EqualTo(lots[i].Id)); Assert.That(restored.RemainingFraction, Is.EqualTo(lots[i].RemainingFraction).Within(.001));
            }
            banner.text = $"실제 수확물 냉장 입고 · 문을 닫고 4℃ 도달\n저장 복원 후 {lots.Count}개 식품 lot의 ID·신선도 유지";
            yield return null; yield return null; CultivationShot("cultivation-cold-chain.png", false);
            foreach (var person in Growers)
            {
                Assert.That(world.Residents.TrySetWorkPriority(person, ResidentWorkKinds.Cooking, 1), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(person, ResidentWorkKinds.Hauling, 2), Is.True);
            }
            foreach (var demand in new[] { ("food:cave-mushroom", 2), ("food:grain", 3), ("raw-water", 2) })
                Assert.That(world.Facilities.TryRequestStock("harvest-kitchen", demand.Item1, demand.Item2), Is.True);
            int sales = world.Shops.CompletedSales;
            foreach (var menuId in new[] { "buffet-cultivation-mushroom-stew", "buffet-cultivation-grain-ration" })
            {
                root.Q("toolbar").style.display = DisplayStyle.Flex;
                foreach (var step in SelectCultivationFacility(new CellCoord(14, 0))) yield return step;
                var menu = root.Q<DropdownField>("dining-menu");
                Assert.That(menu.choices, Does.Contain(menuId)); menu.value = menuId;
                root.Q<IntegerField>("buffet-start").value = 0; root.Q<IntegerField>("buffet-target").value = 1;
                SelectTool("facility-buffet-apply", false);
                Assert.That(world.Shops.TryReadBuffetPlan("harvest-kitchen", menuId, out var selected) && selected.Selected && selected.Target == 1, Is.True);
                root.Q<IntegerField>("dining-price").value = menuId.EndsWith("stew", StringComparison.Ordinal) ? 4 : 3;
                SelectTool("facility-dining-list", false);
                Assert.That(world.Shops.TryReadMenuOffer("harvest-kitchen", menuId, out _), Is.True);
                banner.text = "수확물 조리: 실제 메뉴를 UI에서 선택하고 목표 1개 등록";
                for (int i = 0; i < 4; i++) yield return null;
                CultivationShot(menuId + "-settings.png", true); root.Q("toolbar").style.display = DisplayStyle.None;
                for (int i = 0; i < 220; i++)
                {
                    CultivationTick(world, 1, inputs);
                    world.Shops.TryReadBuffetPlan("harvest-kitchen", menuId, out var cooking);
                    if (i % 3 == 0)
                    {
                        banner.text = $"기존 조리 일감을 주민이 자율 선점\n{menuId} · 완성 {cooking.Ready} · 조리 중 {cooking.InProgress}";
                        yield return null; yield return null; CultivationShot(Path.Combine(CultivationFrames, $"{++frame:D3}.png"), false);
                    }
                    if (cooking.Ready >= 1) break;
                }
                Assert.That(world.Shops.TryReadBuffetPlan("harvest-kitchen", menuId, out var ready) && ready.Ready >= 1, Is.True, menuId);
                Assert.That(world.Shops.TryAdmitDiner(new CellCoord(23, 0), 100, "harvest-kitchen", menuId), Is.True);
                for (int i = 0; i < 100 && world.Shops.CompletedSales == sales; i++)
                {
                    CultivationTick(world, .5, inputs);
                    banner.text = $"손님이 실제 조리된 음식을 식탁에서 먹습니다\n완료된 식사 {world.Shops.CompletedSales - sales} · {menuId}";
                    yield return null; yield return null; CultivationShot(Path.Combine(CultivationFrames, $"{++frame:D3}.png"), false);
                }
                Assert.That(world.Shops.CompletedSales, Is.EqualTo(++sales), menuId);
            }
            banner.text = "수확 → 운반 → 냉장 → 저장 복원 → 두 레시피 조리 → 실제 식사 완료";
            yield return null; yield return null; CultivationShot("cultivation-meals.png", false);
            File.WriteAllText(EvidencePath("cultivation-food-chain.txt"), $"PASS harvested food hauled into cold store; actual cooling to 4C; {lots.Count} lots preserve ID/age after JSON; authored mushroom stew and grain ration selected through UI, cooked by resident and consumed by diners. CompletedSales={sales}, Revenue={world.Shops.Revenue}.\n");
            setFrame(frame);
        }

        private static IEnumerable CaptureGroundHarvest(VisualElement root, Label banner, Action<int> setFrame, int frame)
        {
            var world = CultivationWorld(12); var inputs = new EnvironmentStepInputs(20, 100);
            Assert.That(world.Construction.TryAddSupply("ground-grow-stock", new CellCoord(2, 0), 32, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("ground-grow-stock", "seed:grain", 6), Is.True);
            Assert.That(world.Construction.TryDepositSupply("ground-grow-stock", "raw-water", 12), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("ground-farm", "soil-planter", new CellCoord(6, 0), 0, out reason), Is.True, reason);
            var site = world.Crops.Definitions.Single(s => s.FacilityDefinition == "soil-planter");
            Assert.That(site.HarvestOnGround, Is.True, "The real site SO must select ground output.");
            Assert.That(world.Crops.TrySelectCrop("ground-farm", "slot-1", site.Slots[0].Crops[0].Id, out reason, false), Is.True, reason);
            host.SetEnvironmentInputs(inputs); host.ReplaceWorld(world, host.Coordinates); CultivationCamera(4.5f, 11);
            root.Q("toolbar").style.display = DisplayStyle.None;
            var trace = new List<string> { "frame\tphase\tgameSecond\tgroundGrain\tgroundSeed\twarehouseGrain\twarehouseSeed\treloaded" };
            for (int i = 0; i < 400; i++)
            {
                CultivationTick(world, 1, inputs); world.Crops.TryRead("ground-farm", "slot-1", out var plot);
                if (plot.Job == CultivationJob.Harvest)
                    foreach (string person in Growers) Assert.That(world.Residents.TrySetWorkPriority(person, ResidentWorkKinds.Hauling, 0), Is.True);
                if (i % 8 == 0 || plot.Job == CultivationJob.Harvest || plot.Harvests > 0)
                {
                    banner.text = $"흙 재배대 SO: 바닥 산출 · 주민이 파종·관수·수확\n성장 {plot.Growth:0.0} · {plot.Stage ?? "준비"} · 수확 {plot.Harvests}회";
                    yield return null; yield return null; CultivationShot(Path.Combine(CultivationFrames, $"{++frame:D3}.png"), false);
                    trace.Add($"{frame}\tgrowing\t{cultivationGameTime:F1}\t\t\t\t\tfalse");
                }
                if (plot.Harvests > 0) break;
            }
            foreach (string person in Growers) Assert.That(world.Residents.TrySetWorkPriority(person, ResidentWorkKinds.Hauling, 0), Is.True);
            Assert.That(world.Crops.TryRead("ground-farm", "slot-1", out var harvested) && harvested.Harvests == 1, Is.True);
            int GroundUnits(string item) => world.Construction.Ground.PileSnapshots.Where(p => p.Item == item).Sum(p => p.Inventory.Count(item));
            Assert.That(GroundUnits("food:grain"), Is.EqualTo(3)); Assert.That(GroundUnits("seed:grain"), Is.Zero);
            Assert.That(world.Facilities.TryGetSnapshot("ground-farm", out var farm), Is.True);
            Assert.That(farm.Inventory.Count("food:grain"), Is.Zero);
            banner.text = "수확 완료: 곡물 3개가 실제 바닥 더미로 생성\n운반 허용을 잠시 꺼서 실물을 확인합니다 · 시설 재고에 곡물 0개";
            yield return null; yield return null; CultivationShot("ground-harvest-piles.png", false);
            trace.Add($"{frame}\toutput\t{cultivationGameTime:F1}\t3\t0\t0\t0\tfalse");
            root.Q("toolbar").style.display = DisplayStyle.Flex;
            foreach (var step in SelectCultivationFacility(new CellCoord(6, 0))) yield return step;
            double readAt = EditorApplication.timeSinceStartup + .25;
            while (EditorApplication.timeSinceStartup < readAt) yield return null;
            CultivationShot("ground-harvest-settings.png", true); root.Q("toolbar").style.display = DisplayStyle.None;
            CultivationTick(world, 5, inputs);
            var before = GridWorldPersistence.CaptureForSceneReload(world).construction.groundStock.Single(p => p.item == "food:grain").food.Single();
            Assert.That(before.remaining, Is.LessThan(1000));
            Assert.That(world.Facilities.TryPlaceForSetup("ground-warehouse", "warehouse", new CellCoord(10, 0), 0, out reason), Is.True, reason);
            Assert.That(world.Facilities.TryRequestStock("ground-warehouse", "food:grain", 3), Is.True);
            // Basic grain has no seed output or seed hauling request.
            foreach (string person in Growers)
            {
                Assert.That(world.Residents.TrySetWorkPriority(person, ResidentWorkKinds.Cultivation, 0), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(person, ResidentWorkKinds.Hauling, 1), Is.True);
            }
            bool reloaded = false;
            for (int i = 0; i < 160; i++)
            {
                CultivationTick(world, .25, inputs); world.Facilities.TryGetSnapshot("ground-warehouse", out var store);
                if (!reloaded && store.Inventory.Count("food:grain") == 0 && world.Construction.Workforce.WorkerSnapshots.Any(w => w.Bag.Count("food:grain") > 0))
                { world = CultivationReload(world); host.ReplaceWorld(world, host.Coordinates); host.SetEnvironmentInputs(inputs); reloaded = true; }
                world.Facilities.TryGetSnapshot("ground-warehouse", out store);
                banner.text = $"기존 공통 운반: 바닥에서 창고로 · 운반 중 저장 복원 {reloaded}\n창고 곡물 {store.Inventory.Count("food:grain")}/3";
                yield return null; yield return null; CultivationShot(Path.Combine(CultivationFrames, $"{++frame:D3}.png"), false);
                trace.Add($"{frame}\thauling\t{cultivationGameTime:F1}\t{GroundUnits("food:grain")}\t{GroundUnits("seed:grain")}\t{store.Inventory.Count("food:grain")}\t{store.Inventory.Count("seed:grain")}\t{reloaded}");
                if (store.Inventory.Count("food:grain") == 3) break;
            }
            Assert.That(reloaded, Is.True, "The actual crop output must be captured inside a carrier's real bag.");
            Assert.That(world.Facilities.TryGetSnapshot("ground-warehouse", out var final) && final.Inventory.Count("food:grain") == 3 && final.Inventory.Count("seed:grain") == 0, Is.True);
            Assert.That(world.Facilities.TryReadFoodLot("ground-warehouse", 0, out var food), Is.True);
            Assert.That(food.Id, Is.EqualTo(before.id)); Assert.That(food.RemainingFraction, Is.LessThan(before.remaining / 1000d));
            Assert.That(GroundUnits("food:grain") + GroundUnits("seed:grain"), Is.Zero);
            CultivationShot("ground-harvest-delivered.png", false); File.WriteAllLines(EvidencePath("ground-harvest-trace.tsv"), trace);
            File.WriteAllText(EvidencePath("ground-harvest.txt"), "PASS real SO ground output, one actual harvest creates grain3+seed1, empty facility food stock, ordinary NPC ground hauling, mid-carrier JSON, warehouse receives exactly3+1, same food ID and aged lifetime. Hauling is paused only for the output inspection shot and re-enabled through the ordinary work-priority command.\n");
            setFrame(frame);
        }

        private static IEnumerable CaptureCropStress(VisualElement root, Label banner, Action<int> setFrame, int frame)
        {
            var world = CultivationWorld(12); var mild = new EnvironmentStepInputs(20, 0); var hot = new EnvironmentStepInputs(45, 0);
            Assert.That(world.Construction.TryAddSupply("stress-supply", new CellCoord(2, 0), 32, out var reason), Is.True, reason);
            Assert.That(world.Construction.TryDepositSupply("stress-supply", "seed:mushroom-spores", 6), Is.True);
            Assert.That(world.Construction.TryDepositSupply("stress-supply", "raw-water", 12), Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("stress-bed", "mushroom-bed", new CellCoord(4, 0), 0, out reason), Is.True, reason);
            var site = world.Crops.Definitions.Single(s => s.FacilityDefinition == "mushroom-bed");
            Assert.That(world.Crops.TrySelectCrops("stress-bed", site.Slots.Select(s => s.Key).ToArray(), site.Slots[0].Crops[0].Id, out reason, false), Is.True, reason);
            host.SetEnvironmentInputs(mild); host.ReplaceWorld(world, host.Coordinates); CultivationCamera(1, 8);
            root.Q("toolbar").style.display = DisplayStyle.None;
            bool Planted() => site.Slots.All(s => world.Crops.TryRead("stress-bed", s.Key, out var p) && p.GrowingCrop != null && p.Moisture > .25);
            for (int i = 0; i < 160 && !Planted(); i++) CultivationTick(world, 1, mild);
            Assert.That(Planted(), Is.True, "Actual residents must sow and water all three plots before heat exposure.");
            var sowing = Growers.SelectMany(id => world.Residents.GetRecentActivity(id)).Where(e => e.Description.Contains("파종", StringComparison.Ordinal)).ToArray();
            Assert.That(sowing.Sum(e => e.Count), Is.EqualTo(3), "Each actual sowing must be recorded once before heat exposure.");
            File.WriteAllLines(EvidencePath("crop-journal.txt"), sowing.Select(e => $"{e.EventId}\t{e.Count}\t{e.Description}"));
            foreach (var person in Growers) foreach (var kind in ResidentWorkKinds.Supported)
                Assert.That(world.Residents.TrySetWorkPriority(person, kind, 0), Is.True);
            bool reloaded = false; var trace = new List<string> { "gameSecond\ttemperature\tdamage\tmoisture\tgrowth\tcrop\tharvests" };
            host.SetEnvironmentInputs(hot);
            for (int i = 0; i < 160; i++)
            {
                CultivationTick(world, 1, hot); Assert.That(world.Crops.TryRead("stress-bed", "slot-1", out var plot), Is.True);
                Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.Temperature, plot.Cell, out var temperature), Is.True);
                trace.Add($"{cultivationGameTime:F1}\t{temperature:F2}\t{plot.Damage:F4}\t{plot.Moisture:F4}\t{plot.Growth:F3}\t{plot.GrowingCrop}\t{plot.Harvests}");
                if (!reloaded && plot.Damage >= .2)
                {
                    double damage = plot.Damage; world = CultivationReload(world); host.ReplaceWorld(world, host.Coordinates); host.SetEnvironmentInputs(hot);
                    Assert.That(world.Crops.TryRead("stress-bed", "slot-1", out plot), Is.True);
                    Assert.That(plot.Damage, Is.EqualTo(damage).Within(.001)); reloaded = true;
                    var restoredSowing = Growers.SelectMany(id => world.Residents.GetRecentActivity(id)).Where(e => e.Description.Contains("파종", StringComparison.Ordinal)).ToArray();
                    Assert.That(restoredSowing.Select(e => (e.EventId, e.Count)), Is.EquivalentTo(sowing.Select(e => (e.EventId, e.Count))), "Reload must preserve original sowing records without duplicating them.");
                    root.Q("toolbar").style.display = DisplayStyle.Flex;
                    foreach (var step in SelectCultivationFacility(new CellCoord(4, 0))) yield return step;
                    banner.text = "SO 열 스트레스·증발: 손상 중 저장 복원 후 같은 식물이 이어집니다";
                    double readAt = EditorApplication.timeSinceStartup + .25;
                    while (EditorApplication.timeSinceStartup < readAt) yield return null;
                    CultivationShot("crop-stress-settings.png", true); root.Q("toolbar").style.display = DisplayStyle.None;
                }
                banner.text = $"실제 방 온도 {temperature:0.0}℃ · 손상 {plot.Damage:P0} · 수분 {plot.Moisture:P0}\n{(plot.GrowingCrop == null ? "작물 고사 · 수확물 생성 없음" : "열·건조 규칙으로 생장 정지와 손상 누적")} · 저장 복원 {reloaded}";
                yield return null; yield return null; CultivationShot(Path.Combine(CultivationFrames, $"{++frame:D3}.png"), false);
                if (site.Slots.All(s => world.Crops.TryRead("stress-bed", s.Key, out var p) && p.GrowingCrop == null)) break;
            }
            Assert.That(reloaded, Is.True);
            foreach (var slot in site.Slots)
            {
                Assert.That(world.Crops.TryRead("stress-bed", slot.Key, out var plot), Is.True);
                Assert.That(plot.GrowingCrop, Is.Null); Assert.That(plot.Harvests, Is.Zero);
            }
            Assert.That(world.Facilities.TryGetSnapshot("stress-bed", out var bed), Is.True);
            Assert.That(bed.Inventory.Count("food:cave-mushroom"), Is.Zero);
            CultivationShot("crop-heat-loss.png", false); File.WriteAllLines(EvidencePath("crop-stress-trace.tsv"), trace); setFrame(frame);
        }

        private static IEnumerable CaptureCoolingPresentation(VisualElement root, Label banner, List<string> rows, Action<int> setFrame, int frame)
        {
            var world = CultivationWorld(12); var ambient = new EnvironmentStepInputs(20, 70);
            foreach (var person in Growers) foreach (var kind in ResidentWorkKinds.Supported)
                Assert.That(world.Residents.TrySetWorkPriority(person, kind, kind == ResidentWorkKinds.Hauling ? 1 : 0), Is.True);
            var edges = new List<BoundaryEdit>();
            foreach (int x in new[] { 0, 2, 12 }) edges.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Vertical), new CellBoundary(x == 2 ? BoundaryKind.ClosedDoor : BoundaryKind.Wall)));
            for (int x = 0; x < 12; x++)
            {
                edges.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                edges.Add(new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
            }
            Assert.That(world.TryChangeBoundaries(edges, out _, out _), Is.True);
            foreach (var place in new[] { ("cold-store", "warehouse", 0), ("cooler", "room-cooler", 2), ("power-wire", "wire", 3),
                ("generator", "generator", 4), ("warm-store", "warehouse", 6), ("disposal", "food-disposal", 9) })
                Assert.That(world.Facilities.TryPlaceForSetup(place.Item1, place.Item2, new CellCoord(place.Item3, 0), 0, out string reason), Is.True, reason);
            Assert.That(world.Facilities.TryDepositItem("cold-store", "food:cave-mushroom", 2), Is.True);
            Assert.That(world.Facilities.TryDepositItem("warm-store", "food:cave-mushroom", 2), Is.True);
            host.SetEnvironmentInputs(ambient); host.ReplaceWorld(world, host.Coordinates); CultivationCamera(-.5f, 11);
            root.Q("toolbar").style.display = DisplayStyle.Flex;
            foreach (var step in SelectCultivationFacility(new CellCoord(2, 0))) yield return step;
            Assert.That(root.Q("cooling-settings").resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None));
            root.Q<DoubleField>("cooling-target").value = 4;
            SubmitCultivation(root.Q<Button>("cooling-apply"));
            banner.text = "냉각 UI: 실제 방을 식히고 반대편 방으로 배열 · 목표 4℃";
            CultivationTick(world, .25, ambient);
            for (int i = 0; i < 4; i++) yield return null;
            CultivationShot("cooling-settings.png", true);
            root.Q("toolbar").style.display = DisplayStyle.None;
            for (int i = 0; i < 400; i++)
            {
                CultivationTick(world, .1, ambient);
                world.Facilities.TryGetSnapshot("cooler", out var machine); var cooling = machine.Cooling.Value;
                if (i % 5 != 0 && !(cooling.IntakeTemperature <= cooling.Target && !cooling.RequestsPower)) continue;
                banner.text = $"가동: 냉장실 {cooling.IntakeTemperature:0.0}℃ / 배열실 {cooling.ExhaustTemperature:0.0}℃\n전력 {cooling.PowerFraction:P0} · 실제 흡열 {cooling.RemovedPerSecond:0.0}/초 · 목표 {cooling.Target:0}℃";
                yield return null; yield return null; CultivationShot(Path.Combine(CultivationFrames, $"{++frame:D3}.png"), false);
                rows.Add($"{frame}\tcooling\t{cultivationGameTime:F1}\t\t\t\t\t\t{cooling.IntakeTemperature:F2}\t{cooling.ExhaustTemperature:F2}\t{cooling.RemovedPerSecond:F2}\t");
                if (cooling.IntakeTemperature <= cooling.Target && !cooling.RequestsPower) break;
            }
            Assert.That(world.Facilities.TryGetSnapshot("cooler", out var cold) && cold.Cooling.Value.IntakeTemperature <= 4, Is.True);
            world.Facilities.TryReadFoodLot("cold-store", 0, out var coldFood); world.Facilities.TryReadFoodLot("warm-store", 0, out var warmFood);
            Assert.That(coldFood.RemainingFraction, Is.GreaterThan(warmFood.RemainingFraction));
            long original = coldFood.Id;
            Assert.That(world.TryRemove("power-wire", out _, out _), Is.True);
            world = CultivationReload(world); host.SetEnvironmentInputs(ambient); host.ReplaceWorld(world, host.Coordinates);
            for (int i = 0; i < 24; i++)
            {
                CultivationTick(world, 2, ambient); world.Facilities.TryGetSnapshot("cooler", out var machine); var c = machine.Cooling.Value;
                banner.text = $"전선 철거 · 저장 복원 후 정전\n냉장실 {c.IntakeTemperature:0.0}℃ / 배열실 {c.ExhaustTemperature:0.0}℃ · 흡열 {c.RemovedPerSecond:0.0}/초";
                yield return null; yield return null; CultivationShot(Path.Combine(CultivationFrames, $"{++frame:D3}.png"), false);
            }
            world.Facilities.TryReadFoodLot("cold-store", 0, out coldFood);
            Assert.That(coldFood.Id, Is.EqualTo(original));
            world.Facilities.TryGetSnapshot("cooler", out cold);
            Assert.That(cold.Cooling.Value.PowerFraction, Is.Zero); Assert.That(cold.Cooling.Value.RemovedPerSecond, Is.Zero);
            CultivationShot("cooling-outage.png", false);
            Assert.That(world.Facilities.PreservationIssues.Any(issue => issue.FacilityId == "cooler" &&
                issue.Kind == FacilityPreservationIssueKind.CoolingPower), Is.True);
            root.Q("toolbar").style.display = DisplayStyle.Flex;
            for (int i = 0; i < 90 && !root.Q<Label>("preservation-notice").text.Contains("냉각 전력 부족"); i++) yield return null;
            Assert.That(root.Q<Label>("preservation-notice").text, Does.Contain("냉각 전력 부족"));
            CultivationShot("preservation-outage-notice.png", true);
            root.Q("toolbar").style.display = DisplayStyle.None;
            foreach (var person in Growers) Assert.That(world.Residents.TrySetWorkPriority(person, ResidentWorkKinds.Hauling, 0), Is.True);
            for (int i = 0; i < 1100; i++)
            {
                world.Facilities.TryGetSnapshot("cold-store", out var c); world.Facilities.TryGetSnapshot("warm-store", out var w);
                bool carriedWaste = world.Construction.Workforce.WorkerSnapshots.Any(actor => actor.Bag.SpoiledCount("food:cave-mushroom") > 0);
                if (c.Inventory.SpoiledCount("food:cave-mushroom") + w.Inventory.SpoiledCount("food:cave-mushroom") > 0 || carriedWaste) break;
                CultivationTick(world, 1, ambient);
            }
            Assert.That(world.Facilities.PreservationIssues.Any(issue => issue.Kind == FacilityPreservationIssueKind.SpoiledFood), Is.True);
            root.Q("toolbar").style.display = DisplayStyle.Flex;
            banner.text = "시설별 알림: 실제 부패물 수량과 냉각 전력 부족을 구분합니다\n운반을 잠시 끄고 현물을 확인한 뒤 같은 주민 운반을 재개합니다";
            for (int i = 0; i < 90 && !root.Q<Label>("preservation-notice").text.Contains("부패물"); i++) yield return null;
            Assert.That(root.Q<Label>("preservation-notice").text, Does.Contain("부패물"));
            CultivationShot("preservation-spoilage-notice.png", true);
            root.Q("toolbar").style.display = DisplayStyle.None;
            foreach (var person in Growers) Assert.That(world.Residents.TrySetWorkPriority(person, ResidentWorkKinds.Hauling, 1), Is.True);
            for (int i = 0; i < 120; i++)
            {
                CultivationTick(world, .5, ambient); world.Facilities.TryGetSnapshot("disposal", out var disposal);
                banner.text = $"상한 음식은 실물로 남아 주민이 폐기장으로 운반합니다\n실제 폐기 완료 {disposal.DisposedUnits}/4개 · 검증용 시간 경과";
                yield return null; yield return null; CultivationShot(Path.Combine(CultivationFrames, $"{++frame:D3}.png"), false);
                rows.Add($"{frame}\tdisposal\t{cultivationGameTime:F1}\t\t\t\t\t\t\t\t\t{disposal.DisposedUnits}");
                if (disposal.DisposedUnits == 4) break;
            }
            Assert.That(world.Facilities.TryGetSnapshot("disposal", out var final) && final.DisposedUnits == 4, Is.True);
            Assert.That(world.Facilities.PreservationIssues.Any(issue => issue.Kind == FacilityPreservationIssueKind.SpoiledFood), Is.False);
            CultivationShot("food-disposal.png", false); setFrame(frame);
        }
    }
}
