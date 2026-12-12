using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private const string PreparedBuffetPending = "DungeonStory.PreparedBuffetPending";
        private static IEnumerator preparedBuffetFilm;
        private static void RequestPreparedBuffet()
        {
            PreparedBuffetAuthoring.Apply();
            EditorSceneManager.OpenScene(ScenePath);
            SessionState.SetBool(PreparedBuffetPending, true);
            EditorApplication.isPlaying = true;
        }
        [InitializeOnLoadMethod]
        private static void InstallPreparedBuffet()
        { EditorApplication.update -= ObservePreparedBuffet; EditorApplication.update += ObservePreparedBuffet; }
        private static void ObservePreparedBuffet()
        {
            if (!Application.isPlaying || !SessionState.GetBool(PreparedBuffetPending, false)) return;
            try
            {
                host ??= Object.FindFirstObjectByType<GridWorldBehaviour>();
                if (host == null || host.World == null) return;
                preparedBuffetFilm ??= CapturePreparedBuffet();
                if (preparedBuffetFilm.MoveNext()) return;
                SessionState.SetBool(PreparedBuffetPending, false); EditorApplication.Exit(0);
            }
            catch (Exception error) { SessionState.SetBool(PreparedBuffetPending, false); Debug.LogException(error); EditorApplication.Exit(1); }
        }
        private static IEnumerator CapturePreparedBuffet()
        {
            DungeonStory.Tests.WorldContracts.ItemHandlingPauseTests.NoHoldPreservesMovementBudget();
            DungeonStory.Tests.WorldContracts.ItemHandlingPauseTests.RepeatedHoldDoesNotAccumulateAndOnlyUnblockedStepTimeMoves();
            DungeonStory.Tests.WorldContracts.ItemHandlingPauseTests.QueriesDoNotConsumeTimeAndInvalidArgumentsAreRejected();
            var transitTests = new DungeonStory.Tests.WorldContracts.PreparedBuffetContractTests();
            transitTests.ResidentBuffetDoesNotReserveItsOwnCounterSeats();
            transitTests.ResidentBuffetTransitRestoresTheSameFoodAndReservedSeat(false);
            transitTests.ResidentBuffetTransitRestoresTheSameFoodAndReservedSeat(true);
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BUFFET_BAR_ONLY") == "1")
            {
                var bar = CaptureResidentBar();
                while (bar.MoveNext()) yield return bar.Current;
                yield break;
            }
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            string replay = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_BUFFET_REPLAY");
            if (!string.IsNullOrEmpty(replay))
            {
                var data = JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(replay));
                var template = catalog.CreateWorld(data.width, data.height, new CellData(TerrainKind.Ground, CellArea.Interior),
                    naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                        Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, template, out var resumed, out var error), Is.True, error);
                using var log = new StreamWriter(EvidencePath("replay.tsv")) { AutoFlush = true };
                for (int i = 0; i < 1800; i++)
                {
                    resumed.Tick(.05, new EnvironmentStepInputs(20, 70));
                    foreach (var diner in resumed.Shops.Customers)
                        log.WriteLine($"{i}\t{diner.Id}\t{diner.Cell}\t{diner.Phase}\t{diner.Wallet}\t{diner.CarryingMeal}\t{diner.PurchasedUnits}\t{diner.Progress}\t{diner.TableId}");
                    if (resumed.Shops.Customers.All(c => c.MenuId == null)) break;
                }
                File.WriteAllText(EvidencePath("replay-final.json"), JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(resumed)));
                foreach (string person in new[] { "하린", "도윤", "민서" }.Concat(resumed.Shops.Customers.Select(c => c.CharacterId)))
                    foreach (var entry in resumed.Residents.GetRecentActivity(person)) log.WriteLine($"JOURNAL\t{person}\t{entry.KindId}\t{entry.Count}\t{entry.Description}");
                yield break;
            }
            new DungeonStory.Tests.WorldContracts.PreparedBuffetContractTests().CountersRejectCookingAndNeverTurnRawIngredientsIntoFood();
            new DungeonStory.Tests.WorldContracts.PreparedBuffetContractTests().FreeBuffetChecksTheReservedSeatRouteAndPreservesRejectedServing(false);
            new DungeonStory.Tests.WorldContracts.PreparedBuffetContractTests().FreeBuffetChecksTheReservedSeatRouteAndPreservesRejectedServing(true);
            new DungeonStory.Tests.WorldContracts.PreparedBuffetContractTests().RemovingCheckoutDuringBuffetPaymentPreservesFoodAndRestoresQueueProgress();
            new DungeonStory.Tests.WorldContracts.PreparedBuffetContractTests().RetiredOnCounterCookingRestoresRawStockWithoutFinishingOrDuplicatingFood();
            DungeonStory.Tests.WorldContracts.FacilityCompositionTests.BuffetEmitsHeatOnlyWhileActualCookingAdvances();
            DungeonStory.Tests.WorldContracts.FacilityCompositionTests.ResearchUnlocksKitchenRecipesAndRestoresAlreadyReservedBatches();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BUFFET_CONTRACTS_ONLY") == "1")
            {
                VerifyCookingFacilities();
                File.WriteAllText(EvidencePath("prepared-buffet-contracts.txt"), "PASS prepared-stock refusal/admission/eating, legacy on-counter cooking migration, reusable cooking heat and research/restore; existing boiling/cancel/restore and menu turn handoff.\n");
                yield break;
            }
            var camera = host.WorldCamera;
            var target = new RenderTexture(1920, 720, 24); Assert.That(target.Create(), Is.True);
            var pixels = new Texture2D(1920, 720, TextureFormat.RGB24, false);
            var request = new RenderPipeline.StandardRequest { destination = target };
            var priorTarget = camera.targetTexture;
            using var report = new StreamWriter(EvidencePath("prepared-buffet.txt")) { AutoFlush = true };
            try
            {
                foreach (string type in new[] { "buffet-counter", "unattended-buffet" })
                {
                    var world = catalog.CreateWorld(30, 6, new CellData(TerrainKind.Ground, CellArea.Interior),
                        null, Array.Empty<BuilderProfileSO>(), naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                            Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
                    var air = new EnvironmentStepInputs(20, 70);
                    for (int x = 0; x < 30; x++)
                        Assert.That(world.TryChangeBoundary(new BoundaryCoord(x, 3, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor), out _, out _), Is.True);
                    Assert.That(world.Facilities.TryPlaceForSetup("조리대", "restaurant-kitchen", new CellCoord(3, 0), 0, out var why), Is.True, why);
                    Assert.That(world.Facilities.TryPlaceForSetup("배식대", type, new CellCoord(10, 0), 0, out why), Is.True, why);
                    foreach (int x in new[] { 0, 8, 15, 22, 29 })
                        Assert.That(world.Facilities.TryPlaceForSetup("조명-" + x, "cave-torch", new CellCoord(x, 0), 0, out why), Is.True, why);
                    Assert.That(world.Facilities.TryPlaceForSetup("계산대", "shop-checkout", new CellCoord(17, 0), 0, out why), Is.True, why);
                    Assert.That(world.Facilities.TryPlaceForSetup("식탁", "commons-table", new CellCoord(24, 0), 0, out why), Is.True, why);
                    string tableService = world.Facilities.Definitions.Single(d => d.Id == "commons-table").DiningStationId("식탁");
                    var kitchenDefinition = world.Facilities.Definitions.Single(d => d.Id == "restaurant-kitchen");
                    foreach (var recipe in kitchenDefinition.ProductionOptions)
                        if (world.Facilities.TryReadProductionPlan("조리대", recipe.Key, out _))
                            Assert.That(world.Facilities.TryPauseProductionPlan("조리대", recipe.Key), Is.True);
                    foreach (var who in new[] { ("하린", 2, ResidentWorkKinds.Production), ("도윤", 8, ResidentWorkKinds.Hauling), ("민서", 21, ResidentWorkKinds.Checkout) })
                    {
                        Assert.That(world.Construction.Workforce.TryAdd(who.Item1, new CellCoord(who.Item2, 0), 8,
                            origin: new CharacterOriginProfile(3, Array.Empty<InitialProficiency>(), who.Item1, "beastfolk")), Is.True);
                        Assert.That(world.Residents.TryEnroll(who.Item1), Is.True);
                        Assert.That(world.Residents.TrySetSchedule(who.Item1, 0, 24, ResidentScheduleSlot.Work), Is.True);
                        foreach (string kind in ResidentWorkKinds.Supported)
                            Assert.That(world.Residents.TrySetWorkPriority(who.Item1, kind, kind == who.Item3 ? 1 : 0), Is.True);
                        Assert.That(world.TryGrantStartingEquipmentForSetup(who.Item1, new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt" }), Is.True);
                    }
                    Assert.That(world.Facilities.TryDepositItem("조리대", "survival:preserved_food", 8), Is.True);
                    Assert.That(world.Facilities.TryDepositItem("조리대", "drinking-water", 8), Is.True);
                    // Legacy ingredients can remain in an old counter, but can never cook there.
                    Assert.That(world.Facilities.TryDepositItem("배식대", "survival:preserved_food", 1), Is.True);
                    Assert.That(world.Facilities.TryDepositItem("배식대", "drinking-water", 1), Is.True);
                    Assert.That(world.Shops.TrySetMenuPrice("배식대", "buffet-stew", 3), Is.True);
                    Assert.That(world.Shops.TrySetBuffetPlan("배식대", "buffet-stew", 0, 4), Is.True);
                    string recipeKey = kitchenDefinition.ProductionOptions.Single(r => r.Product == "stew").Key;
                    Assert.That(world.Facilities.TryQueueProduction("조리대", recipeKey, 4), Is.True);
                    host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
                    camera.rect = new Rect(0, 0, 1, 1); camera.aspect = 1920f / 720;
                    camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(14.5f, 1.35f, -10));
                    camera.orthographicSize = 5.2f;
                    for (int i = 0; i < 8; i++) yield return null;
                    VerifyDiningArtwork();
                    string folder = EvidencePath(type + "-frames"); Directory.CreateDirectory(folder);
                    using var trace = new StreamWriter(Path.Combine(folder, "frames.tsv")) { AutoFlush = true };
                    trace.WriteLine("frame\tseconds\tkitchenStew\tcounterStew\tcarryStew\tprogress\tcustomers\teating\tsales\tcarryingMeals\tphases");
                    bool cooked = false, carried = false, displayed = false, ate = false, restoredCooking = false, restoredHaul = false;
                    var diningRestores = new System.Collections.Generic.HashSet<string>();
                    var eaters = new System.Collections.Generic.HashSet<int>();
                    int admitted = 0;
                    var guests = new System.Collections.Generic.List<string>();
                    for (int frame = 0; frame < 1400; frame++)
                    {
                        world.Tick(.05, air);
                        Assert.That(world.Facilities.TryGetSnapshot("조리대", out var kitchen), Is.True);
                        Assert.That(world.Facilities.TryGetSnapshot("배식대", out var counter), Is.True);
                        int bag = world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count("stew"));
                        cooked |= kitchen.Progress > 0;
                        carried |= bag > 0;
                        displayed |= counter.Inventory.Count("stew") > 0;
                        ate |= world.Shops.Customers.Any(c => c.Phase == ShopPhase.Eating);
                        Assert.That(counter.Definition.PreparesMeals, Is.False);
                        Assert.That(counter.Progress, Is.Zero);


                        if (!restoredCooking && kitchen.Progress > 0) { VerifyRestore(world, false); restoredCooking = true; }
                        if (!restoredHaul && bag > 0) { VerifyRestore(world, true); restoredHaul = true; }
                        if (admitted < 2 && counter.Inventory.Available("stew") > 0)
                        {
                            File.WriteAllText(EvidencePath(type + "-admission.txt"), "permit=" + world.Shops.CanAdmitNewCustomers + "\n" +
                                world.Shops.DescribeDiningAccessForQa(new CellCoord(0, 0)));
                            Assert.That(world.Shops.TryAdmitDiner(new CellCoord(0, 0), 100, "배식대", "buffet-stew"), Is.True,
                                "Prepared counter admission failed; inspect " + type + "-admission.txt"); admitted++;
                            guests.Add(world.Shops.Customers.Last().CharacterId);
                            Assert.That(world.TryGrantStartingEquipmentForSetup(world.Shops.Customers.Last().CharacterId,
                                new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers" }), Is.True);
                        }
                        foreach (var diner in world.Shops.Customers)
                        {
                            Assert.That(diner.TableId == null || diner.TableId == tableService, Is.True, diner.TableId);
                            if (diner.Phase == ShopPhase.Eating)
                            {
                                Assert.That(diner.Cell.X, Is.InRange(24, 26));
                                Assert.That(diner.Wallet, Is.EqualTo(97));
                                Assert.That(diner.CarryingMeal, Is.False);
                                eaters.Add(diner.Id);
                            }
                            string stage = diner.Phase == ShopPhase.ToMealPickup ? "pickup" : diner.Phase == ShopPhase.Paying ? "paying" :
                                diner.Phase == ShopPhase.ToDiningTable && diner.Wallet == 97 ? "paid-carry" : diner.Phase == ShopPhase.Eating ? "eating" : null;
                            if (stage != null && diningRestores.Add(stage)) VerifyDiningRestore(world, stage);
                        }
                        yield return null;
                        RenderPipeline.SubmitRenderRequest(camera, request);
                        var active = RenderTexture.active;
                        try
                        {
                            RenderTexture.active = target; pixels.ReadPixels(new Rect(0, 0, 1920, 720), 0, 0, false);
                            File.WriteAllBytes(Path.Combine(folder, $"{frame:D4}.png"), pixels.EncodeToPNG());
                        }
                        finally { RenderTexture.active = active; }
                        trace.WriteLine($"{frame}\t{(frame + 1) * .05:F2}\t{kitchen.Inventory.Count("stew")}\t{counter.Inventory.Count("stew")}\t{bag}\t{kitchen.Progress:F3}\t{world.Shops.Customers.Count}\t{ate}\t{world.Shops.CompletedSales}\t{world.Shops.Customers.Count(c => c.CarryingMeal)}\t{string.Join(";", world.Shops.Customers.Select(c => c.Phase.ToString()))}");
                        if (frame > 300 && world.Shops.CompletedSales == 2 && eaters.Count == 2 && world.Shops.Customers.All(c => c.MenuId == null) && bag == 0 && world.Facilities.ReadProductionQueue("조리대").Count == 0)
                            break;
                    }
                    Assert.That(cooked && carried && displayed && ate && restoredCooking && restoredHaul, Is.True, type + " cooking/hauling/display/eating/restore sequence incomplete.");
                    Assert.That(world.Shops.CompletedSales, Is.EqualTo(2));
                    Assert.That(eaters.Count, Is.EqualTo(2));
                    Assert.That(diningRestores.Count, Is.EqualTo(4));
                    Assert.That(world.Residents.GetRecentActivity("민서").Where(e => e.KindId == "journal:checkout").Sum(e => e.Count), Is.EqualTo(2));
                    foreach (string guest in guests) Assert.That(Meals(world, new[] { guest }), Is.EqualTo(1));
                    Assert.That(TotalFood(world) + Meals(world, guests.Concat(new[] { "하린", "도윤", "민서" })), Is.EqualTo(9));
                    Assert.That(world.Residents.GetRecentActivity("하린").Where(e => e.Description.Contains("조리대 / stew")).Sum(e => e.Count), Is.EqualTo(4));
                    File.WriteAllText(EvidencePath(type + "-final.json"), JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                    report.WriteLine("PASS " + type + ": actual resident processing and replenishment; two separate reserved dining seats; pickup -> carried dish -> existing staffed checkout payment -> table eating; pickup/payment/paid-carry/eating restore; paid evacuation keeps purchased food; two guest meals each once; 9 food units conserved across stock/dishes/actual staff and guest meals; cashier journal2 and production journal4.");

                    void VerifyDiningRestore(GridWorld source, string stage)
                    {
                        var checkpoint = GridWorldPersistence.CaptureForSceneReload(source);
                        File.WriteAllText(EvidencePath(type + "-" + stage + ".json"), JsonUtility.ToJson(checkpoint));
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint, source, out var resumed, out var error), Is.True, stage + " " + error);
                        Assert.That(TotalStew(resumed), Is.EqualTo(TotalStew(source)), stage);
                        int expectedSales = source.Shops.CompletedSales + source.Shops.Customers.Count(c => c.MenuId != null && c.Wallet == 100);
                        if (stage == "paid-carry")
                        {
                            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint, source, out var leaving, out error), Is.True, error);
                            leaving.Shops.BeginEvacuation(); leaving.Tick(leaving.WorkStepDurationSeconds, air);
                            var after = GridWorldPersistence.CaptureForSceneReload(leaving);
                            Assert.That(after.shops.orders, Is.Empty);
                            Assert.That(after.shops.customers.Sum(c => c.boughtItems.Count(i => i == "stew")), Is.GreaterThanOrEqualTo(1));
                            Assert.That(leaving.Shops.CompletedSales, Is.EqualTo(source.Shops.CompletedSales));
                            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(after, leaving, out _, out error), Is.True, error);
                        }
                        for (int i = 0; i < 1800 && resumed.Shops.Customers.Any(c => c.MenuId != null); i++) resumed.Tick(.05, air);
                        Assert.That(resumed.Shops.Customers.All(c => c.MenuId == null), Is.True, stage);
                        Assert.That(resumed.Shops.CompletedSales, Is.EqualTo(expectedSales), stage + " double charge");
                        var customerIds = source.Shops.Customers.Select(c => c.CharacterId).ToArray();
                        foreach (string guest in customerIds) Assert.That(Meals(resumed, new[] { guest }), Is.EqualTo(1), stage);
                        Assert.That(TotalFood(resumed) + Meals(resumed, customerIds.Concat(new[] { "하린", "도윤", "민서" })), Is.EqualTo(9), stage);
                    }

                    void VerifyRestore(GridWorld source, bool continueHaul)
                    {
                        var save = GridWorldPersistence.CaptureForSceneReload(source);
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, source, out var restored, out var reason), Is.True, reason);
                        Assert.That(TotalStew(restored), Is.EqualTo(TotalStew(source)));
                        if (!continueHaul) return;
                        Assert.That(restored.Shops.TryCancelBuffetPlan("배식대"), Is.True);
                        var cancelled = GridWorldPersistence.CaptureForSceneReload(restored);
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(cancelled, restored, out restored, out reason), Is.True, reason);
                        for (int i = 0; i < 200; i++) restored.Tick(.05, air);
                        Assert.That(TotalFood(restored) + Meals(restored, new[] { "하린", "도윤", "민서" }), Is.EqualTo(9));
                    }
                }
            }
            finally { camera.targetTexture = priorTarget; target.Release(); Object.DestroyImmediate(target); Object.DestroyImmediate(pixels); }
            var barFilm = CaptureResidentBar();
            while (barFilm.MoveNext()) yield return barFilm.Current;
            static int Meals(GridWorld world, System.Collections.Generic.IEnumerable<string> people) =>
                people.Sum(id => world.Residents.GetRecentActivity(id).Where(e => e.KindId == "journal:meal").Sum(e => e.Count));
            static int TotalFood(GridWorld world)
            {
                bool Food(string item) => item is "stew" or "survival:preserved_food";
                var saved = GridWorldPersistence.CaptureForSceneReload(world);
                return world.Facilities.Snapshots.Sum(f => f.Inventory.Count("stew") + f.Inventory.Count("survival:preserved_food")) +
                    world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count("stew") + w.Bag.Count("survival:preserved_food")) +
                    world.Construction.Ground.PileSnapshots.Sum(p => p.Inventory.Count("stew") + p.Inventory.Count("survival:preserved_food")) +
                    saved.shops.orders.Sum(o => o.food.Where(f => Food(f.item)).Sum(f => f.units)) +
                    saved.shops.residentOrders.Sum(o => o.order.food.Where(f => Food(f.item)).Sum(f => f.units)) +
                    saved.shops.pendingMealDrops.Sum(o => o.food.Where(f => Food(f.item)).Sum(f => f.units)) +
                    saved.shops.customers.Sum(c => c.boughtItems.Count(Food));
            }
            static int TotalStew(GridWorld world) => world.Facilities.Snapshots.Sum(f => f.Inventory.Count("stew")) +
                world.Construction.Workforce.WorkerSnapshots.Sum(w => w.Bag.Count("stew")) + world.Shops.Customers.Count(c => c.MealPrepared);
        }

        private static void VerifyDiningArtwork()
        {
            var entries = AssetDatabase.LoadAssetAtPath<FacilityArtCatalogSO>("Assets/Resources/FacilityArtCatalog.asset").Compile();
            foreach (string id in new[] { "commons-table", "demo-commons-table", "quest:dining-table" })
            {
                var art = entries[id];
                Assert.That(art.Seating, Is.Not.Null, id);
                Assert.That(art.AlignToWalkSurface, Is.True, id);
                Assert.That(art.Contents, Is.Null, id);
                Assert.That(art.ConstructionWidth, Is.EqualTo(3), id);
                Assert.That(art.ContactShadowSize.x, Is.GreaterThan(2.5f), id);
                Assert.That(art.DetailWidth, Is.EqualTo(3), id);
            }
            Assert.That(entries["unattended-buffet"].Foreground.name, Is.EqualTo("buffet-front"), "Use the actual counter panel, never the retired pan lids.");
            int foreground = 0, background = 0;
            foreach (var map in Object.FindObjectsByType<UnityEngine.Tilemaps.Tilemap>(FindObjectsSortMode.None))
            {
                if (map.transform.parent == null || map.transform.parent.name != "Facility sprite layers") continue;
                var used = new UnityEngine.Tilemaps.TileBase[map.GetUsedTilesCount()];
                int count = map.GetUsedTilesNonAlloc(used);
                for (int i = 0; i < count; i++)
                    if (used[i] is UnityEngine.Tilemaps.Tile tile && tile.sprite == entries["commons-table"].Body)
                    { if (map.name == "Foreground") foreground++; else if (map.name == "Body") background++; }
            }
            Assert.That(background, Is.Zero, "The shared table body/foreground sprite must not be submitted twice.");
            Assert.That(foreground, Is.EqualTo(1));
        }

        private static IEnumerator CaptureResidentBar()
        {
            var world = DungeonStory.Tests.WorldContracts.PreparedBuffetContractTests.CreateResidentBarScene();
            host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
            var camera = host.WorldCamera;
            camera.rect = new Rect(0, 0, 1, 1); camera.aspect = 1920f / 720;
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(10, 1.35f, -10));
            camera.orthographicSize = 4.2f;
            var target = new RenderTexture(1920, 720, 24); Assert.That(target.Create(), Is.True);
            var pixels = new Texture2D(1920, 720, TextureFormat.RGB24, false);
            var request = new RenderPipeline.StandardRequest { destination = target };
            var prior = camera.targetTexture; camera.targetTexture = target;
            string folder = EvidencePath("resident-bar-frames"); Directory.CreateDirectory(folder);
            using var trace = new StreamWriter(Path.Combine(folder, "frames.tsv")) { AutoFlush = true };
            trace.WriteLine("frame\tseconds\tphase\tmeals\tready\tcell\tcarrying\ttravel");
            bool eating = false, carried = false, pickedUp = false;
            try
            {
                for (int i = 0; i < 8; i++) yield return null;
                for (int frame = 0; frame < 800; frame++)
                {
                    world.Tick(.05, new EnvironmentStepInputs(20, 70));
                    Assert.That(world.Residents.TryRead("bar-resident", out var resident), Is.True);
                    bool ordered = world.Shops.TryReadResidentMeal("bar-resident", out var table, out var phase, out _);
                    bool holding = world.Shops.IsCarryingResidentMeal("bar-resident");
                    carried |= holding;
                    pickedUp |= ordered && phase == DungeonStory.World.Industry.ShopPhase.ToMealPickup;
                    if (ordered && phase == DungeonStory.World.Industry.ShopPhase.Eating)
                    {
                        Assert.That(world.Facilities.TryGetServiceSnapshot(table, out var chosen), Is.True);
                        Assert.That(chosen.Id, Is.EqualTo("resident-table"));
                        int slot = Enumerable.Range(0, chosen.Definition.Seats).Single(s => chosen.SeatHolder(s) == "bar-resident");
                        Assert.That(chosen.TryReadSeatPosition(slot, out var seatedCell, out _), Is.True);
                        Assert.That(world.Construction.Workforce.WorkerSnapshots.Single(w => w.Id == "bar-resident").Cell, Is.EqualTo(seatedCell));
                        eating = true;
                    }
                    Assert.That(world.Facilities.TryGetSnapshot("bar-counter", out var counter), Is.True);
                    yield return null;
                    RenderPipeline.SubmitRenderRequest(camera, request);
                    var active = RenderTexture.active;
                    try
                    {
                        RenderTexture.active = target; pixels.ReadPixels(new Rect(0, 0, 1920, 720), 0, 0, false);
                        File.WriteAllBytes(Path.Combine(folder, $"{frame:D4}.png"), pixels.EncodeToPNG());
                    }
                    finally { RenderTexture.active = active; }
                    var worker = world.Construction.Workforce.WorkerSnapshots.Single(w => w.Id == "bar-resident");
                    trace.WriteLine($"{frame}\t{(frame + 1) * .05:F2}\t{(ordered ? phase.ToString() : "None")}\t{resident.Meals}\t{counter.Inventory.Count("stew")}\t{worker.Cell}\t{holding}\t{worker.TravelFraction}");
                    if (frame == 20)
                    {
                        var rgb = pixels.GetRawTextureData<byte>(); int visible = 0;
                        for (int i = 0; i < rgb.Length - 2; i += 3)
                            if (rgb[i] + rgb[i + 1] + rgb[i + 2] > 18) visible++;
                        Assert.That(visible, Is.GreaterThan(1000), "The actual bar capture must contain visible lit gameplay.");
                    }
                    if (eating && resident.Meals > 0 && !ordered)
                    {
                        Assert.That(counter.Inventory.Count("stew") + resident.Meals, Is.EqualTo(4));
                        Assert.That(counter.OccupiedSeats, Is.Zero);
                        Assert.That(carried && pickedUp, Is.True, "The resident must collect and visibly carry its actual serving.");
                        Assert.That(world.Facilities.TryGetSnapshot("resident-table", out var dining), Is.True);
                        Assert.That(dining.OccupiedSeats, Is.Zero);
                        Assert.That(world.Residents.GetRecentActivity("bar-resident").Where(e => e.KindId == "journal:meal").Sum(e => e.Count), Is.EqualTo(resident.Meals));
                        File.WriteAllText(EvidencePath("resident-bar.txt"), $"PASS actual resident AI reserves a separate table, collects and carries its buffet serving, consumes {resident.Meals} of four prepared meals, releases the seat and records each meal once; no washing/cleanup task. Pickup/carry restore and handling pause contracts passed.\n");
                        yield break;
                    }
                }
                Assert.Fail("The resident must finish its actual buffet meal.");
            }
            finally { camera.targetTexture = prior; target.Release(); Object.DestroyImmediate(target); Object.DestroyImmediate(pixels); }
        }
    }
}
