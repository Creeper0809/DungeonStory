using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        // Controlled initial layouts, real public commands/AI and the game's own renderer.
        // Fixed simulation steps are encoded at the same 20 Hz; capture I/O is not a benchmark.
        private static IEnumerator CaptureGameplayFilm()
        {
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var camera = host.WorldCamera;
            var previousTarget = camera.targetTexture;
            var target = new RenderTexture(1280, 720, 24, RenderTextureFormat.ARGB32);
            Assert.That(target.Create(), Is.True);
            var pixels = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            var request = new RenderPipeline.StandardRequest { destination = target };
            var air = new EnvironmentStepInputs(20, 70);
            string output = EvidencePath("gameplay-film"); Directory.CreateDirectory(output);
            using var result = new StreamWriter(Path.Combine(output, "results.txt")) { AutoFlush = true };
            var failures = new System.Collections.Generic.List<string>();
            result.WriteLine("Unity Play capture. Controlled starts; real game simulation and installed PixelSet artwork. 0.05 game seconds/frame, encode 20 fps. Not a frame performance benchmark.");
            SaveDemoGame("pixel-demo-overview.png");
            try
            {
                var scenes = (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_GAMEPLAY_SCENES") ?? "hauling,daily-life,customers,defense").Split(',');
                Assert.That(scenes.All(s => new[] { "hauling", "daily-life", "customers", "defense" }.Contains(s)), Is.True, "Unknown film scene");
                foreach (string scene in scenes)
                {
                    CellData[] filmCells = null;
                    if (scene == "hauling")
                    {
                        filmCells = new CellData[18 * 4];
                        for (int y = 0; y < 4; y++) for (int x = 0; x < 18; x++)
                            filmCells[y * 18 + x] = new CellData(TerrainKind.Ground, x < 6 ? CellArea.Exterior : CellArea.Interior);
                    }
                    var world = catalog.CreateWorld(18, 4, new CellData(TerrainKind.Ground, CellArea.Interior),
                        null, Array.Empty<BuilderProfileSO>(), filmCells,
                        naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water",100,20,.1),
                            Array.Empty<LiquidCellVolume>(),Array.Empty<ResourceSiteDefinition>(),Array.Empty<ResourceSitePlacement>()));
                    for (int x = scene == "hauling" ? 6 : 0; x < 18; x++)
                        Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(x, 3, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)) }, out _, out var boundaryError), Is.True, boundaryError.ToString());
                    int length = scene == "customers" ? 800 : scene == "hauling" ? 900 : scene == "daily-life" ? 600 : 400;
                    if (scene == "hauling")
                    {
                        Place("창고", "demo-start-storage", 14);
                        Assert.That(world.Construction.Ground.TryDrop(At(3), "wood", 6), Is.True);
                        Add("하린", 5, false);
                    }
                    else if (scene == "daily-life")
                    {
                        Place("식탁", "demo-commons-table", 5); Place("침대", "bed", 12);
                        Assert.That(world.Facilities.TryDepositItem("식탁", "meal", 2), Is.True);
                        Assert.That(world.Facilities.TryDepositItem("식탁", "drinking-water", 2), Is.True);
                        Add("하린", 2, true); Add("도윤", 9, true);
                        var save = GridWorldPersistence.CaptureForSceneReload(world);
                        foreach (var actor in save.residents.actors)
                            foreach (var need in actor.needs)
                                need.value = need.id == (actor.id == "하린" ? "need:hunger" : "need:sleep") ? .12 : 1;
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var restored, out var why), Is.True, why);
                        world = restored;
                    }
                    else if (scene == "customers")
                    {
                        Place("계산대", "shop-checkout", 7); Place("진열대", "shop-shelf", 12);
                        Assert.That(world.Facilities.TryDepositItem("진열대", "drinking-water", 12), Is.True);
                        Add("미르", 6, true);
                        foreach (var kind in ResidentWorkKinds.Supported)
                            Assert.That(world.Residents.TrySetWorkPriority("미르", kind, kind == ResidentWorkKinds.Checkout ? 1 : 0), Is.True);
                        Assert.That(world.Shops.TryAssignCashier("계산대", "미르"), Is.True);
                    }
                    else
                    {
                        for (int x=10; x<=13; x++)
                            Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)) }, out _, out _), Is.True);
                        Assert.That(world.Facilities.TryPlaceForSetup("경비 포탑", "watch-turret", new CellCoord(11,1), 0, out var why), Is.True, why);
                    }
                    host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
                    camera.targetTexture = target; camera.rect = new Rect(0,0,1,1); camera.aspect = 1280f/720;
                    camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(9,1.25f,-10));
                    camera.orthographicSize = 5.35f;
                    for (int i=0;i<8;i++) yield return null;
                    string folder = Path.Combine(output, scene); Directory.CreateDirectory(folder);
                    using var trace = new StreamWriter(Path.Combine(folder,"frames.tsv")) { AutoFlush = true };
                    trace.WriteLine("frame\tgameSeconds\tbagWood\tstoredWood\tmealCount\taction1\taction2\tcustomers\tsales\tshots\thits\tdown\tworkerX\tnextX\ttravel");
                    bool sawCargo=false, sawEating=false, sawSleeping=false;
                    for (int frame=0;frame<length;frame++)
                    {
                        if (scene=="customers" && frame % 80 == 0 && frame<=160)
                            Assert.That(world.Shops.TryAdmit(At(1), 100, 1), Is.True);
                        if (scene=="defense" && frame % 60 == 0 && frame<=180)
                            Assert.That(world.Defense.TryEnter("invader:brute", At(1), At(17)), Is.True);
                        world.Tick(.05, air);
                        yield return null;
                        RenderPipeline.SubmitRenderRequest(camera, request);
                        var active=RenderTexture.active;
                        try { RenderTexture.active=target; pixels.ReadPixels(new Rect(0,0,1280,720),0,0,false); File.WriteAllBytes(Path.Combine(folder,$"{frame:D4}.png"),pixels.EncodeToPNG()); }
                        finally { RenderTexture.active=active; }
                        int cargo=world.Construction.Workforce.TryReadWorker("하린",out var worker)?worker.Bag.Count("wood"):0;
                        int stored=world.Facilities.TryGetSnapshot("창고",out var depot)?depot.Inventory.Count("wood"):0;
                        world.Residents.TryRead("하린",out var one); world.Residents.TryRead("도윤",out var two);
                        sawCargo |= cargo>0; sawEating |= one.Meals>0; sawSleeping |= two.UsingFacility && two.TargetId=="침대";
                        trace.WriteLine($"{frame}\t{(frame+1)*.05:R}\t{cargo}\t{stored}\t{one.Meals}\t{one.ActivityId}:{one.Action}\t{two.ActivityId}:{two.Action}\t{world.Shops.Customers.Count}\t{world.Shops.CompletedSales}\t{world.Defense.Shots}\t{world.Defense.Hits}\t{world.Defense.DownedCount}\t{worker.Cell.X}\t{worker.NextCell?.X}\t{worker.TravelFraction:R}");
                    }
                    bool complete = scene == "hauling" ? sawCargo && world.Facilities.TryGetSnapshot("창고",out var stock) && stock.Inventory.Count("wood")==6
                        : scene == "daily-life" ? sawEating && sawSleeping : scene == "customers" ? world.Shops.CompletedSales>0 : world.Defense.Hits>0;
                    if (!complete) failures.Add(scene);
                    result.WriteLine($"{(complete ? "PASS" : "FAIL")} {scene}: frames={length}, cargo={sawCargo}, meal={sawEating}, sleep={sawSleeping}, sales={world.Shops.CompletedSales}, shots={world.Defense.Shots}, hits={world.Defense.Hits}");
                    void Place(string id,string type,int x) { Assert.That(world.Facilities.TryPlaceForSetup(id,type,At(x),0,out var error),Is.True,error); }
                    void Add(string id,int x,bool enroll)
                    {
                        Assert.That(world.Construction.Workforce.TryAdd(id,At(x),4,origin:new CharacterOriginProfile(id=="도윤"?12:3,Array.Empty<InitialProficiency>(),id,"beastfolk")),Is.True);
                        if(enroll) Assert.That(world.Residents.TryEnroll(id),Is.True);
                        Assert.That(world.TryGrantStartingEquipmentForSetup(id,new[]{"equipment-item:clothing:underwear","equipment-item:clothing:shirt"}),Is.True);
                    }
                }
                Assert.That(failures, Is.Empty, "Captured scenarios with missing completion evidence");
            }
            finally { camera.targetTexture=previousTarget; target.Release(); UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(pixels); }
            static CellCoord At(int x) => new(x,0);
        }
    }
}
