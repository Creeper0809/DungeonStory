using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Runtime;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        public static void RequestSurfaceLife() => BeginDemoRunPlay(false, surface:true);
        private static bool SurfaceProof => SessionState.GetBool(DemoRunProofKey + ".surface", false);

        private static IEnumerator CaptureSurfaceLife()
        {
            using var scope = new DemoVerificationSaveScope();
            using var log = new StreamWriter(EvidencePath(LocalMapProof ? "map.txt" : "surface.txt")) { AutoFlush=true };
            // The order overlay needs both loose stones and a boulder, plus an accessible fishing bank.
            foreach (int seed in LocalMapProof ? new[] { 1241 } : new[] { 61429, 73911, 1217 })
            {
                foreach(var f in DemoRunFrames(22)) yield return f;
                var document=Object.FindFirstObjectByType<DemoStartFlow>().GetComponent<UIDocument>();
                var root=document.rootVisualElement;
                BindDemoCapture(document,1920,1080);
                foreach(var f in DemoRunFrames(10)) yield return f;
                DemoRunClick(root,"new-game");
                root.Q<TextField>("seed-field").value=seed.ToString(System.Globalization.CultureInfo.InvariantCulture);
                DemoRunClick(root,"generate-map");
                foreach(var f in DemoRunFrames(12)) yield return f;
                var region=scope.Scenario.CreateDraft(seed).Region;
                var chart=root.Q("map-chart");
                var projection=new CampaignMapProjection(region, new Rect(0,0,chart.contentRect.width,chart.contentRect.height));
                using(var pointer=PointerDownEvent.GetPooled(new Event {type=EventType.MouseDown,button=0,mousePosition=chart.LocalToWorld(projection.Center(region.Home))}))
                { pointer.target=chart; chart.SendEvent(pointer); }
                DemoRunClick(root,"choose-residents");
                foreach(var f in DemoRunFrames(10)) yield return f;
                ReleaseDemoCapture();
                DemoRunClick(root,"begin-game");
                foreach(var f in DemoRunScene("Demo")) yield return f;
                host=Object.FindFirstObjectByType<GridWorldBehaviour>();host.SetSimulationSpeed(0);
                Assert.That(host.GetComponent<GridSandboxTools>().SavePath,Is.EqualTo(scope.Files.Current));
                root=host.GetComponent<UIDocument>().rootVisualElement;
                BindDemoCapture(host.GetComponent<UIDocument>(),2560,1440);
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_HUNT_CAPTURE") == "1")
                {
                    ReleaseDemoCapture();
                    log.WriteLine("Hunting verification");
                    var hunt = CaptureHunting(scope.Scenario, log);
                    try { while (hunt.MoveNext()) yield return hunt.Current; }
                    finally { (hunt as IDisposable)?.Dispose(); }
                    yield break;
                }
                var world=host.World;
                var ground=world.Construction.Ground;
                Assert.That(world.Facilities.TryGetSnapshot(scope.Scenario.DemoCoreId,out var core),Is.True);
                var sites=ground.NodeSnapshots.Where(n=>!n.ExcavatesTerrain && n.DefinitionId.StartsWith("surface:",StringComparison.Ordinal)).OrderBy(n=>n.Cell.X).ToArray();
                log.WriteLine($"seed={seed} start={core.Cell} width={world.Grid.Width} surface={sites.Length}");
                foreach(var site in sites) log.WriteLine($"{site.Cell} {site.DefinitionId} x{site.Units}");
                Assert.That(sites.Any(n=>n.DefinitionId=="surface:tree"),Is.True);
                Assert.That(sites.Any(n=>n.Roams),Is.True);
                Assert.That(sites.Any(n=>n.DefinitionId=="surface:fishing"),Is.False);
                Assert.That(sites.Any(n=>n.Swims),Is.True);
                foreach(var site in sites.Where(n=>n.Swims)) Assert.That(ground.IsSwimmingWater(site.Cell),Is.True);
                foreach(var rock in ground.NodeSnapshots.Where(n=>n.OrderGroup=="stone"))
                {
                    log.WriteLine($"stone source {rock.DefinitionId} {rock.Cell} x{rock.Units}");
                    if (rock.DefinitionId=="stone") Assert.That(rock.Units,Is.InRange(4,6));
                    if (rock.DefinitionId=="surface:boulder") Assert.That(rock.Units,Is.InRange(8,12));
                }
                void CameraAt(float x,float y,float zoom)
                {
                    host.WorldCamera.orthographicSize=zoom;
                    host.WorldCamera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x,y,-10));
                }
                CameraAt(core.Cell.X+.5f,core.Cell.Y+3.5f,8.2f);
                foreach(var f in DemoRunFrames(14)) yield return f;
                if (LocalMapProof)
                {
                    if (FrameProof)
                    {
                        CameraAt(core.Cell.X-2,core.Cell.Y+2,7.2f);
                        foreach(var f in CaptureBuildMaterials(root, log, core.Id)) yield return f;
                        yield break;
                    }
                    if (OrderPreviewProof)
                    {
                        foreach(var f in CaptureOrderInspectors(root,log,core.Cell,CameraAt)) yield return f;
                        CameraAt(core.Cell.X+.5f,core.Cell.Y+3.5f,8.2f);
                        DemoRunClick(root,"orders-open");
                        foreach(var f in DemoRunFrames(10)) yield return f;
                        foreach(var f in CheckOrderArea(root,log)) yield return f;
                        log.WriteLine("PASS resource inspectors and previews");
                        yield break;
                    }
                    VerifyStoneArt(log);
                    foreach(var frame in CaptureLocalMap(root,log)) yield return frame;
                    foreach(var frame in CaptureSwimming(log)) yield return frame;
                    // The speed buttons advance wildlife. Record the starting bank before unpausing.
                    foreach(var frame in CheckTimeControls(root,log)) yield return frame;
                    foreach(var frame in CaptureMapDanger(root,scope.Scenario,log)) yield return frame;
                    log.WriteLine("All local map and alert checks complete. Fishing verification follows.");
                    var production=VerifyFishing(scope.Scenario,log);
                    var tools=host.GetComponent<GridSandboxTools>();
                    var scene=tools.CaptureCheckpoint();
                    scene.world=GridWorldPersistence.CaptureForSceneReload(production);
                    scene.speed=0;
                    tools.PrepareCheckpoint(scene,scope.Scenario,out _)();
                    Assert.That(host.World.Facilities.TryGetSnapshot("bank-trial",out var stand),Is.True);
                    CameraAt(stand.Cell.X+2.5f,stand.Cell.Y+1,4.5f);
                    foreach(var f in DemoRunFrames(10)) yield return f;
                    SaveDemoGame("harvested-river.png",false);
                    tools.SendMessage("Apply",stand.Cell,SendMessageOptions.RequireReceiver);
                    foreach(var f in DemoRunFrames(10)) yield return f;
                    SaveDemoGame("fishing-panel.png");
                    foreach(var frame in CaptureCast(stand.Cell,log)) yield return frame;
                    yield break;
                }
                SaveDemoGame($"surface-{seed}-start.png");
                VerifySurfaceOverlays(world,log);
                if (seed==1217)
                {
                    CameraAt(core.Cell.X+.5f,core.Cell.Y+1.15f,4.5f);
                    foreach(var f in DemoRunFrames(10)) yield return f;
                    SaveDemoGame("soil-detail.png",false);
                    // Opposite slopes of the same hill in this seed.
                    foreach (int step in new[] { 71, 80 })
                    {
                        CameraAt(step,core.Cell.Y+.35f,2.4f);
                        foreach(var f in DemoRunFrames(10)) yield return f;
                        SaveDemoGame($"step-{step}.png",false);
                        VerifySurfaceCorner(world,log,step,core.Cell.Y,step==71 ? 1 : -1);
                    }
                }
                CameraAt(core.Cell.X+.5f,core.Cell.Y+3.7f,11.5f);
                foreach(var f in DemoRunFrames(9)) yield return f;
                SaveDemoGame($"surface-{seed}-wide.png",false);
                foreach (string key in new[] { "river-fish","ruins","tree","old-camp" })
                {
                    var options=sites.Where(n=>n.DefinitionId=="surface:"+key).OrderBy(n=>Math.Abs(n.Cell.X-core.Cell.X)).ToArray();
                    if(options.Length==0) continue;
                    var centre=options[0].Cell;
                    CameraAt(Mathf.Clamp(centre.X+.5f,12,world.Grid.Width-12),centre.Y+3.7f,6.6f);
                    foreach(var f in DemoRunFrames(8)) yield return f;
                    SaveDemoGame($"surface-{seed}-{key}.png",false);
                }
                if(seed==61429)
                {
                    CameraAt(core.Cell.X,core.Cell.Y+3.5f,7.8f);
                    DemoRunClick(root,"orders-open");
                    foreach(var f in DemoRunFrames(7)) yield return f;
                    foreach(var (command,group) in new[]
                    {
                        ("hunt","surface:deer"), ("hunt","surface:river-fish"), ("survey","surface:old-camp"), ("log","wood")
                    })
                    {
                        foreach(var f in OpenOrderFilters(root,command)) yield return f;
                        var filter=root.Q<Button>("orders-filter-"+group);
                        Assert.That(filter,Is.Not.Null,"Harvest filter "+group);
                        Assert.That(filter.ClassListContains("order-filter-on"),Is.True,"Default filter "+group);
                        Assert.That(filter.worldBound.width,Is.GreaterThan(0),"Visible filter "+group);
                        foreach(var f in CloseOrderFilters(root)) yield return f;
                    }
                    SaveDemoGame($"surface-{seed}-menu.png");
                    DemoRunClick(root,"orders-open");
                }
                if(seed==1217)
                {
                    var target=sites.Where(n=>n.DefinitionId=="surface:tree")
                        .OrderBy(n=>Math.Abs(n.Cell.X-core.Cell.X)).First();
                    CameraAt(target.Cell.X+2,target.Cell.Y+3,7.2f);
                    host.GetComponent<GridSandboxTools>().SendMessage("Apply",target.Cell,SendMessageOptions.RequireReceiver);
                    foreach(var f in DemoRunFrames(12)) yield return f;
                    var button=root.Q<Button>("selected-ground-harvest");
                    Assert.That(button.Q<Label>(className:"command-caption").text,Is.EqualTo("벌목"));
                    Assert.That(button.worldBound.width,Is.GreaterThan(0));
                    SaveDemoGame($"surface-{seed}-inspect.png");
                    DemoRunClick(root,"selected-ground-harvest");
                    foreach(var f in DemoRunFrames(8)) yield return f;
                    Assert.That(ground.TryReadNode(target.Cell,out var ordered) && ordered.OrderedUnits==target.Units,Is.True);
                    DemoRunClick(root,"selected-ground-harvest-cancel");
                    Assert.That(ground.TryReadNode(target.Cell,out var cancelled) && cancelled.OrderedUnits==0,Is.True);
                    log.WriteLine("PASS selected tree inspector order and cancellation");
                    VerifySurfaceOrders(world,core.Cell,log);
                }
                if(seed==1217) break;
                root.Q<Foldout>("game-menu").value=true;
                DemoRunClick(root,"demo-return-title");
                ReleaseDemoCapture();
                DemoRunClick(root,"demo-return-unsaved");
                foreach(var frame in DemoRunScene("DemoTitle")) yield return frame;
            }
            VerifyNewSurfaceSettings(scope.Scenario,log);
            VerifyFishing(scope.Scenario,log);
        }

        private static void VerifySurfaceCorner(GridWorld world,TextWriter log,int x,int y,int direction)
        {
            var hidden=new CellCoord(direction>0 ? x : x-1,y-1);
            Assert.That(world.Exploration.Read(hidden),Is.EqualTo(Exploration.CellKnowledge.Unknown),$"Diagonal {hidden}");
            // Sample a small patch to average over the authored grain of the soil.
            float Brightness(float inset)
            {
                var point=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x+direction*inset,y-inset,0));
                var pixel=host.WorldCamera.WorldToScreenPoint(point);
                int px=Mathf.RoundToInt(pixel.x), py=Mathf.RoundToInt(pixel.y);
                int radius=Mathf.Max(1,frameScene.height/64);
                var pixels=frameScene.GetPixelData<Color32>(0);
                int sum=0;
                for(int row=py-radius;row<py+radius;row++)
                for(int col=px-radius;col<px+radius;col++)
                {
                    var rgb=pixels[row*frameScene.width+col];
                    sum+=rgb.r+rgb.g+rgb.b;
                }
                return (float)sum/(4*radius*radius);
            }

            // Reuse the capture projection, including the camera rect above the HUD.
            var previous=host.WorldCamera.targetTexture;
            float near, middle, deep;
            try
            {
                host.WorldCamera.targetTexture=frameTarget;
                near=Brightness(.13f);
                middle=Brightness(.48f);
                deep=Brightness(.84f);
            }
            finally { host.WorldCamera.targetTexture=previous; }
            log.WriteLine($"step {x} diagonal={hidden} unknown, RGB sum near={near:F2} middle={middle:F2} deep={deep:F2}");
            Assert.That(near,Is.GreaterThan(middle),$"Lit corner {hidden}");
            Assert.That(middle,Is.GreaterThan(0),$"Corner falloff {hidden}");
            Assert.That(deep,Is.Zero,$"Opaque underground {hidden}");
        }

        private static IEnumerable CaptureOrderInspectors(VisualElement root,TextWriter log,CellCoord origin,Action<float,float,float> cameraAt)
        {
            var world=host.World;
            var ground=world.Construction.Ground;
            log.WriteLine("Inspecting resources and order previews");
            new DungeonStory.Tests.WorldContracts.PendingExcavationPlanContractTests()
                .HuntPreviewFollowsOrdersAndHabitatWithoutConsumingTheTarget();
            log.WriteLine("PASS hunt eligibility, duplicate, cancellation, dry fish");
            var toolsForOrders = host.GetComponent<GridSandboxTools>();
            var visible = ground.NodeSnapshots.Where(n => world.Exploration.Read(n.Cell) ==
                DungeonStory.World.Exploration.CellKnowledge.Visible && n.OrderedUnits==0)
                .OrderBy(n=>Math.Abs(n.Cell.X-origin.X)+Math.Abs(n.Cell.Y-origin.Y)).ToArray();
            foreach (var entry in new[] {
                (name:"fish", node:visible.First(n=>n.Swims)),
                (name:"stone", node:visible.First(n=>n.DefinitionId=="stone")),
                (name:"log", node:visible.First(n=>n.OrderGroup=="wood")),
                (name:"excavate", node:visible.First(n=>n.ExcavatesTerrain)) })
            {
                var node=entry.node;
                cameraAt(node.Cell.X+.5f,node.Cell.Y+1.5f,5.5f);
                toolsForOrders.SendMessage("Apply", node.Cell, SendMessageOptions.RequireReceiver);
                foreach(var f in DemoRunFrames(10)) yield return f;
                var summary=root.Q<Label>("selection-summary");
                SaveDemoGame("inspector-"+entry.name+".png");
                log.WriteLine($"Inspector {entry.name} {node.Cell}: {summary.text}");
                Assert.That(summary.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(summary.worldBound.height, Is.Positive);
                string itemName=host.Definition.ItemDisplayName(node.Item);
                Assert.That(summary.text, Does.Contain(itemName).And.Contain(node.Swims ? $"최대 {node.Units}개" : $"×{node.Units}"));
                if (node.ExcavatesTerrain && host.Definition.Content.HarvestDisplayName(node.DefinitionId)==itemName)
                    Assert.That(summary.text,Is.EqualTo($"굴착 시 {itemName} ×{node.Units}"));
                Assert.That(summary.text, Does.Not.Contain("미지정").And.Not.Contain("지시 0").And.Not.Contain("1마리"));
                Assert.That(root.Q("facility-page-sales").Contains(root.Q("shop-operations")), Is.True);
                Assert.That(root.Q("facility-expansion").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q("facility-close"), Is.Null);
                if (node.Swims)
                {
                    Assert.That(summary.text, Does.Contain("체력"));
                    Assert.That(root.Q("logistics-settings").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                }
                var (caption,icon) = entry.name switch
                {
                    "fish" => ("사냥","order-hunt"),
                    "stone" => ("채집","order-gather"),
                    "log" => ("벌목","order-log"),
                    "excavate" => ("굴착","order-excavate"),
                    _ => throw new ArgumentOutOfRangeException()
                };
                const string order="selected-ground-harvest", cancel=order+"-cancel";
                void ClickTile(string key,string text,string symbol)
                {
                    var tile=root.Q<Button>(key);
                    Assert.That(tile.parent,Is.SameAs(root.Q("facility-command-buttons")));
                    Assert.That(tile.enabledInHierarchy && tile.ClassListContains("command-tile"),Is.True,key);
                    Assert.That(tile.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                    var glyph=tile.Q<Image>(className:"command-glyph");
                    var title=tile.Q<Label>(className:"command-caption");
                    Assert.That(title.text,Is.EqualTo(text));
                    Assert.That(glyph.userData,Is.EqualTo(symbol));
                    Assert.That(glyph.worldBound.yMax,Is.LessThanOrEqualTo(title.worldBound.yMin+1));
                    Assert.That(tile.worldBound.xMin,Is.GreaterThan(root.Q("facility-controls").worldBound.xMax));
                    Assert.That(tile.worldBound.xMax,Is.LessThanOrEqualTo(root.worldBound.xMax));
                    var at=tile.worldBound.center;
                    Assert.That(root.panel.Pick(at),Is.SameAs(tile),key);
                    LocalMapGesture(tile,at,at);
                }
                if (entry.name=="stone")
                {
                    Assert.That(node.Units,Is.GreaterThan(2));
                    var split=root.Q<Foldout>("logistics-settings");
                    var amount=root.Q<IntegerField>("facility-units");
                    split.value=true;
                    amount.value=node.Units+1;
                    foreach(var f in DemoRunFrames(5)) yield return f;
                    Assert.That(root.Q("facility-harvest").resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                    ClickTile(order,caption,icon);
                    foreach(var f in DemoRunFrames(6)) yield return f;
                    Assert.That(ground.TryReadNode(node.Cell,out var unchanged) && unchanged.OrderedUnits==0,Is.True);
                    Assert.That(root.Q<Label>("status").text,Does.Contain("지정"));
                    amount.value=2;
                    ClickTile(order,caption,icon);
                    foreach(var f in DemoRunFrames(10)) yield return f;
                    Assert.That(ground.TryReadNode(node.Cell,out var partialNode) && partialNode.OrderedUnits==2,Is.True);
                    Assert.That(root.Q(order).worldBound.xMax,Is.LessThan(root.Q(cancel).worldBound.xMin));
                    Assert.That(root.Q<Label>("status").text,Is.Empty);
                    SaveDemoGame("inspector-partial.png");
                    ClickTile(cancel,"지시 취소","cancel");
                    split.value=false;
                    foreach(var f in DemoRunFrames(10)) yield return f;
                    Assert.That(ground.TryReadNode(node.Cell,out var unmarked) && unmarked.OrderedUnits==0,Is.True);
                    log.WriteLine("PASS split quantity, rejection, side by side actions and cancel");
                }
                ClickTile(order,caption,icon);
                foreach(var f in DemoRunFrames(12)) yield return f;
                Assert.That(ground.TryReadNode(node.Cell,out var ordered),Is.True);
                Assert.That(ordered.OrderedUnits==node.Units || node.ExcavatesTerrain && ground.HasExcavationPlan(node.Cell),Is.True);
                Assert.That(root.Q(order).resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                SaveDemoGame("inspector-"+entry.name+"-cancel.png");
                ClickTile(cancel,node.Swims ? "사냥 취소" : "지시 취소","cancel");
                foreach(var f in DemoRunFrames(10)) yield return f;
                Assert.That(ground.TryReadNode(node.Cell,out var restored) && restored.OrderedUnits==0,Is.True);
                Assert.That(ground.HasExcavationPlan(node.Cell),Is.False);
                Assert.That(root.Q(cancel).resolvedStyle.display,Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q(order).resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                log.WriteLine($"PASS {caption} tile, pointer hit, order and cancellation");
                host.GetComponent<GridSandboxTools>().DismissFacilityPanel();
                foreach(var f in DemoRunFrames(6)) yield return f;
            }
        }

        private static void VerifyStoneArt(TextWriter log)
        {
            var rock = host.Definition.Content.FindHarvestAppearance("stone");
            Assert.That(rock.GroundSprite.name, Is.EqualTo("moss-stones"));
            Assert.That(rock.GroundWidthCells, Is.EqualTo(1f).Within(.001f));
            var harvest = Object.FindObjectsByType<UnityEngine.Tilemaps.Tilemap>(FindObjectsSortMode.None)
                .Single(map => map.name == "Harvest sprites");
            var cell = host.World.Construction.Ground.NodeSnapshots.First(n => n.DefinitionId == "stone").Cell;
            Assert.That(harvest.GetSprite(new Vector3Int(cell.X,cell.Y,0)), Is.EqualTo(rock.GroundSprite));
            foreach (string path in new[] { "Assets/Settings/World/Demo/DemoSiteArt.asset",
                "Assets/Scripts/World/Presentation/Resources/DungeonSiteArt.asset" })
            {
                var art = AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.WorldSiteArtSO>(path);
                var meadow = Enumerable.Range(0,art.SceneryCount(false)).Select(i => art.ScenerySprite(false,i)).ToArray();
                Assert.That(meadow, Is.Not.Empty, path);
                CollectionAssert.DoesNotContain(meadow, rock.GroundSprite, path);
                CollectionAssert.IsEmpty(meadow.Select(s => s.name).Intersect(new[] {
                    "meadow_mossy_rock", "meadow_3x1_fern_moss", "meadow_2x1_fern_stones" }), path);
                log.WriteLine($"PASS {art.name}: {meadow.Length} meadow sprites, no decorative rocks");
            }
            log.WriteLine($"PASS one-cell harvest sprite {rock.GroundSprite.name} at {cell}");
        }

        private static void VerifySurfaceOverlays(GridWorld world, TextWriter log)
        {
            var overlay = Object.FindObjectsByType<UnityEngine.Tilemaps.Tilemap>(FindObjectsSortMode.None)
                .Single(map => map.name == "Embedded resource sprites");
            int stone = 0, veins = 0;
            foreach (var node in world.Construction.Ground.NodeSnapshots)
            {
                if (!node.ExcavatesTerrain || !world.Grid.TryGetCell(node.Cell, out var cell) || !cell.IsNaturalTerrain) continue;
                var art = host.Definition.Content.FindHarvestAppearance(node.DefinitionId);
                if (!art) continue;
                var at = new Vector3Int(node.Cell.X, node.Cell.Y, 1);
                if (art.EmbeddedVeinVariantCount > 0)
                {
                    var sprite = overlay.GetSprite(at);
                    bool matches = false;
                    for (int i = 0; i < art.EmbeddedVeinVariantCount; i++)
                        if (sprite == art.ReadEmbeddedVeinSprite(i)) { matches = true; break; }
                    if (!matches) Assert.Fail($"Missing embedded vein at {node.Cell} ({node.DefinitionId})");
                    veins++;
                }
                else if (art.GroundSprite && !world.Facilities.MatchesItem(node.Item, "#mineral"))
                {
                    if (overlay.HasTile(at)) Assert.Fail($"Duplicated natural ground at {node.Cell} ({node.DefinitionId})");
                    stone++;
                }
            }
            Assert.That(stone, Is.Positive, "Expected ordinary natural rock with standalone art.");
            Assert.That(veins, Is.Positive, "Expected natural ore with embedded art.");
            log.WriteLine($"PASS natural rock without duplicate sprite={stone}, embedded veins retained={veins}");
        }

        private static void VerifyNewSurfaceSettings(DemoScenarioSO scenario, TextWriter log)
        {
            var defaults=scenario.GenerationDefaults;
            foreach(int density in new[]{0,400})
            {
                var settings=new TerrainGeneration.LocalGenerationSettings(defaults.Relief,(int)defaults.SurfaceLakeFrequency,
                    (int)defaults.UndergroundLakeFrequency,(int)defaults.LakeSize,(int)defaults.CaveFrequency,
                    density,density,defaults.MapSize,defaults.ResourceFrequencies);
                var draft=scenario.CreateDraft(61429,settings);
                Assert.That(draft.TryChooseSettlement(draft.Region.Home,out string reason),Is.True,reason);
                var world=scenario.CreateWorld(draft,out _);
                var count=world.Construction.Ground.NodeSnapshots.Count(n=>n.DefinitionId.StartsWith("surface:",StringComparison.Ordinal));
                Assert.That(count>0,Is.EqualTo(density>0));
                log.WriteLine($"PASS generation density {density}% surface nodes={count}");
            }
        }

        private static IEnumerable CaptureSwimming(TextWriter log)
        {
            var world=host.World;
            var field=world.Construction.Ground;
            var fish=field.NodeSnapshots.Where(n=>n.Swims).OrderBy(n=>n.Cell.X).ToArray();
            Assert.That(fish.Length,Is.GreaterThan(0));
            var near=fish[0].Cell;
            var spot=(from dx in new[]{-1,1} from dy in new[]{1,0,2}
                let at=new CellCoord(near.X+dx,near.Y+dy)
                where field.IsBank(at) && world.Grid.TryGetCell(new CellCoord(at.X,at.Y-1),out var floor) &&
                    floor.Area==CellArea.Blocked && floor.IsNaturalTerrain && !field.TryReadNode(at,out _)
                select at).First();
            Assert.That(world.Facilities.TryPlaceForSetup("shore-view","fishing-stand",spot,0,out var issue),Is.True,issue);
            var camera=host.WorldCamera;
            camera.orthographicSize=4.21875f;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(
                new Vector3(spot.X+.5f+Mathf.Sign(near.X-spot.X)*4.5f,spot.Y-.45f,-10));
            foreach(var f in DemoRunFrames(9)) yield return f;
            SaveDemoGame("river-start.png",false);
            var previous=camera.targetTexture;
            var stream=new RenderTexture(960,540,24);
            stream.Create();
            bool moved=false;
            try
            {
                camera.targetTexture=stream;
                for(int k=0;k<280;k++)
                {
                    world.Tick(.05,host.EnvironmentInputs);
                    yield return null;
                    var swimmers=field.NodeSnapshots.Where(n=>n.Swims).ToArray();
                    Assert.That(swimmers.Length,Is.EqualTo(fish.Length));
                    foreach (var actor in swimmers)
                    {
                        Assert.That(field.IsSwimmingWater(actor.Cell),Is.True,actor.Cell.ToString());
                        if (actor.MovedAt < 0 || actor.Cell.Equals(actor.PreviousCell)) continue;
                        moved = true;
                        Assert.That(actor.SwimDuration, Is.Positive);
                        if (actor.Cell.X != actor.PreviousCell.X && actor.Cell.Y != actor.PreviousCell.Y)
                        {
                            Assert.That(field.IsSwimmingWater(new CellCoord(actor.Cell.X, actor.PreviousCell.Y)), Is.True);
                            Assert.That(field.IsSwimmingWater(new CellCoord(actor.PreviousCell.X, actor.Cell.Y)), Is.True);
                        }
                    }
                    UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,
                        new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination=stream });
                    WriteDemoTexture(stream,$"swim-{k:000}.png");
                }
            }
            finally
            {
                camera.targetTexture=previous;
                stream.Release();
                Object.DestroyImmediate(stream);
            }
            Assert.That(moved,Is.True);
            SaveDemoGame("river-end.png",false);
            log.WriteLine($"PASS fish moved through water, 280 frames at 20 fps, facility art fixture {spot}");
        }

        private static string CheckFishingPosition(GridWorld world, CellCoord bank) =>
            FishingOperator(world, bank) ?? throw new AssertionException($"No operator on the bank at {bank}");

        private static string FishingOperator(GridWorld world, CellCoord bank)
        {
            Assert.That(world.Facilities.TryGetSnapshot("bank-trial", out var site), Is.True);
            Assert.That(world.Facilities.TryReadProductionBank(site.Id, out var position, out var assigned), Is.True);
            Assert.That(position, Is.EqualTo(bank));
            Assert.That(world.Liquids.DepthAt(position), Is.LessThanOrEqualTo(.08f));
            foreach (var w in world.Construction.Workforce.WorkerSnapshots)
                if (w.Id == assigned && world.Residents.TryRead(w.Id, out var resident) && resident.TargetId == site.Id && w.Cell.Equals(position))
                    return w.Id;
            return null;
        }

        // Hunger at the next catch depends on the length of the preceding hunt. Verify meal location
        // on a copy with one hungry operator and the real first catch still at the stand.
        private static void CheckBankMeal(GridWorld world, CellCoord bank, string operatorId, TextWriter log)
        {
            var input = GridWorldPersistence.CaptureForSceneReload(world);
            var person = input.residents.actors.Single(row => row.id == operatorId);
            person.needs.Single(row => row.id == "need:hunger").value = .08;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(input, world, out var meal, out var reason), Is.True, reason);
            Assert.That(meal.Facilities.TryGetSnapshot("bank-trial", out var site), Is.True);
            Assert.That(site.Inventory.Count("food:river-fish"), Is.Positive, "First catch available to the operator");
            bool ateOnBank = false;
            for (int i = 0; i < 300; i++)
            {
                meal.Tick(.05, host.EnvironmentInputs);
                Assert.That(meal.Residents.TryRead(operatorId, out var resident), Is.True);
                Assert.That(meal.Construction.Workforce.TryReadWorker(operatorId, out var worker), Is.True);
                if (i % 40 == 0) log.WriteLine($"Bank meal trial {operatorId} {worker.Cell} {resident.TargetId} {resident.Action}");
                if (resident.TargetId != "bank-trial" || resident.Action != "Eating simple meal") continue;
                Assert.That(worker.Cell, Is.EqualTo(bank));
                Assert.That(meal.Liquids.DepthAt(worker.Cell), Is.LessThanOrEqualTo(.08f));
                ateOnBank = true;
                break;
            }
            Assert.That(ateOnBank, Is.True, "This trial should include the operator's meal break");
            log.WriteLine($"PASS hungry operator {operatorId} eats from the first catch on dry bank {bank} (separate copy)");
        }

        private static IEnumerable CaptureCast(CellCoord bank, TextWriter log)
        {
            var camera = host.WorldCamera;
            var world = host.World;
            Assert.That(world.Construction.Ground.TryReadBankWater(bank, out var water), Is.True);
            camera.orthographicSize = 4.21875f;
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(
                new Vector3(bank.X + .5f + Mathf.Sign(water.X - bank.X) * 2.3f, bank.Y + .42f, -10));
            var previous = camera.targetTexture;
            var stream = new RenderTexture(960, 540, 24);
            stream.Create();
            try
            {
                camera.targetTexture = stream;
                foreach(var f in DemoRunFrames(5)) yield return f;
                int captured = 0;
                string angler = null;
                double first = 0, last = 0;
                // A restored station can have partial work before a resident returns to the bank.
                Assert.That(world.Facilities.TryGetSnapshot("bank-trial", out var restored), Is.True);
                log.WriteLine($"Restored fishing progress={restored.Progress}, operator={FishingOperator(world,bank) ?? "unassigned"}");
                for (int step = 0; step < 1200 && captured < 120; step++)
                {
                    world.Tick(.05, host.EnvironmentInputs);
                    yield return null;
                    Assert.That(world.Facilities.TryGetSnapshot("bank-trial", out var site), Is.True);
                    if (captured == 0)
                    {
                        if (site.Progress == restored.Progress) continue;
                        Assert.That(site.Progress, Is.GreaterThan(restored.Progress));
                        angler = CheckFishingPosition(world, bank);
                        first = site.Progress;
                        log.WriteLine($"Cast started {angler} {bank} progress={first} operating={site.OperatingFraction}");
                    }
                    Assert.That(CheckFishingPosition(world, bank), Is.EqualTo(angler));
                    Assert.That(site.Progress, Is.GreaterThanOrEqualTo(last));
                    last = site.Progress;
                    UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,
                        new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination=stream });
                    WriteDemoTexture(stream,$"cast-{captured++:000}.png");
                }
                Assert.That(captured, Is.EqualTo(120));
                Assert.That(last, Is.GreaterThan(first));
                log.WriteLine($"PASS operator {angler} stayed on bank {bank}, progress {first:F3} to {last:F3}, 120 frames at 20 fps");
                CheckBankMeal(world, bank, angler, log);
                bool ateOnBank = false;
                // GridWorld runs production before the resident can leave or switch jobs in the same step.
                void TickFishing()
                {
                    var operatorAtStart = FishingOperator(world, bank);
                    world.Tick(.05, host.EnvironmentInputs);
                    Assert.That(world.Facilities.TryGetSnapshot("bank-trial", out var current), Is.True);
                    if (current.Progress != last)
                        Assert.That(operatorAtStart, Is.Not.Null, $"Progress changed without an operator at {bank}");
                    last = current.Progress;
                }
                for (int step = 0; step < 1500 && last < .946; step++)
                {
                    TickFishing();
                    yield return null;
                    foreach (var w in world.Construction.Workforce.WorkerSnapshots)
                    {
                        if (!world.Residents.TryRead(w.Id, out var resident) || resident.TargetId != "bank-trial" ||
                            resident.Action != "Eating simple meal") continue;
                        Assert.That(w.Cell, Is.EqualTo(bank), "A meal taken from the stand must stay on dry ground");
                        if (!ateOnBank) log.WriteLine($"PASS {w.Id} eating at {bank} in frame {captured}");
                        ateOnBank = true;
                    }
                    UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,
                        new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination=stream });
                    WriteDemoTexture(stream,$"cast-{captured++:000}.png");
                }
                log.WriteLine($"Continuous cast through frame {captured-1}");
                log.WriteLine($"Unmodified recording included an operator meal: {ateOnBank}");
                Assert.That(last, Is.GreaterThanOrEqualTo(.946));
                bool finished = false;
                const string product = "food:river-fish";
                int Catches() => world.Construction.Workforce.WorkerSnapshots
                    .Where(w => world.Residents.TryRead(w.Id, out _))
                    .Sum(w => world.Residents.GetRecentActivity(w.Id)
                        .Where(row => row.Description.Contains("bank-trial / " + product, StringComparison.Ordinal))
                        .Sum(row => row.Count));
                int previousCatches = Catches();
                Assert.That(world.Facilities.TryGetSnapshot("bank-trial", out var waiting), Is.True);
                int previousStock = waiting.Inventory.Count(product);
                Assert.That(world.Construction.Ground.NodeSnapshots.Any(n => n.Swims), Is.False);
                foreach (var worker in world.Construction.Workforce.WorkerSnapshots)
                    if (world.Residents.TryRead(worker.Id, out var resident))
                        log.WriteLine($"Reel {worker.Id} {worker.Cell} {worker.Stage} {resident.TargetId} {resident.Action}");
                for (int k = 0; k < 48; k++)
                {
                    double before = last;
                    TickFishing();
                    yield return null;
                    finished |= last < before;
                    UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,
                        new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination=stream });
                    WriteDemoTexture(stream,$"reel-{k:000}.png");
                }
                Assert.That(finished, Is.True, "Second fishing cycle did not complete");
                Assert.That(world.Facilities.TryGetSnapshot("bank-trial", out var landed), Is.True);
                Assert.That(landed.Inventory.Count(product), Is.EqualTo(previousStock + 1));
                Assert.That(Catches(), Is.EqualTo(previousCatches + 1));
                Assert.That(world.Construction.Ground.NodeSnapshots.Any(n => n.Swims), Is.False);
                log.WriteLine("PASS second catch after restored production, 48 reel frames at 20 fps, +1 fish, +1 activity, no wild fish");
            }
            finally
            {
                camera.targetTexture = previous;
                stream.Release();
                Object.DestroyImmediate(stream);
            }
        }

        private static GridWorld VerifyFishing(DemoScenarioSO scenario,TextWriter log)
        {
            const string station = "bank-trial", product = "food:river-fish";
            for (int seed=61429;seed<61449;seed++)
            {
                var draft=scenario.CreateDraft(seed);
                Assert.That(draft.TryChooseSettlement(draft.Region.Home,out string reason),Is.True,reason);
                var trial=scenario.CreateWorld(draft,out var inputs);
                Assert.That(trial.Facilities.TryGetSnapshot(scenario.DemoCoreId,out var core),Is.True);
                var ground=trial.Construction.Ground;
                var wild=ground.NodeSnapshots.Where(n=>n.Swims).OrderBy(n=>Math.Abs(n.Cell.X-core.Cell.X)).FirstOrDefault();
                if (!wild.Swims || Math.Abs(wild.Cell.X-core.Cell.X)>14) continue;
                var people=trial.Construction.Workforce.WorkerSnapshots.Where(w=>trial.Residents.TryRead(w.Id,out _)).Select(w=>w.Id).ToArray();
                foreach (var id in people)
                {
                    Assert.That(trial.Residents.TrySetSchedule(id,0,24,ResidentScheduleSlot.Work),Is.True);
                    foreach (string kind in new[]{ResidentWorkKinds.Harvesting,ResidentWorkKinds.Hauling,ResidentWorkKinds.Construction,ResidentWorkKinds.Production})
                        Assert.That(trial.Residents.TrySetWorkPriority(id,kind,1),Is.True);
                }
                int Journal(string token) => people.Sum(id=>trial.Residents.GetRecentActivity(id)
                    .Where(line=>line.Description.Contains(token,StringComparison.Ordinal)).Sum(line=>line.Count));
                var fish=wild.Cell;
                var bank=(from dx in new[]{-1,1} from dy in new[]{1,0,2}
                    let at=new CellCoord(fish.X+dx,fish.Y+dy)
                    where ground.IsBank(at) && trial.Grid.TryGetCell(new CellCoord(at.X,at.Y-1),out var floor) &&
                        floor.Area==CellArea.Blocked && floor.IsNaturalTerrain && !ground.TryReadNode(at,out _)
                    select at).FirstOrDefault();
                if (!ground.IsBank(bank)) continue;
                log.WriteLine($"Trial seed={seed} home={core.Cell} fish={fish} bank={bank}");
                void Wait(Func<bool> done, int limit, string label)
                {
                    for (int k=0;k<limit*5 && !done();k++) trial.Tick(.2,inputs);
                    if (done()) return;
                    foreach (var w in trial.Construction.Workforce.WorkerSnapshots)
                        if (trial.Residents.TryRead(w.Id,out var resident))
                            log.WriteLine($"{w.Id} {w.Cell} {w.Stage} {resident.ActivityId} {resident.Action}");
                    Assert.Fail(label);
                }
                Assert.That(ground.TryOrderHarvest(fish,wild.Units),Is.True);
                Assert.That(ground.TryCancelHarvest(fish),Is.True);
                Assert.That(Journal(product),Is.Zero);
                StockHuntingTrip(trial, true);
                Assert.That(ground.TryOrderHarvest(fish,wild.Units),Is.True);
                Wait(()=>!ground.TryReadWildlife(wild.Wildlife.Id,out _),150,"No catch");
                Assert.That(Journal(product),Is.EqualTo(1),"One successful hunt");
                var landed=ground.PileSnapshots.Where(p=>p.Item==product).Sum(p=>p.Inventory.Count(product));
                Assert.That(landed,Is.EqualTo(wild.Units));
                log.WriteLine($"PASS hunt yielded {landed} fish, one harvest record and none for cancellation");
                Assert.That(trial.Construction.TryStart("inland","fishing-stand",core.Cell,0,out reason),Is.False);
                Assert.That(reason,Does.Contain("물가"),reason);
                int remaining=4;
                foreach(var tree in ground.NodeSnapshots.Where(n=>n.Item=="wood" && !n.ExcavatesTerrain && n.OrderedUnits==0)
                    .OrderBy(n=>Math.Abs(n.Cell.X-core.Cell.X)))
                {
                    if (!trial.Exploration.IsWorkAllowed(tree.Cell)) continue;
                    int take=Math.Min(remaining,tree.Units);
                    Assert.That(ground.TryOrderHarvest(tree.Cell,take),Is.True);
                    remaining-=take;
                    if(remaining==0) break;
                }
                Assert.That(remaining,Is.Zero);
                Assert.That(trial.Construction.TryStart(station,"fishing-stand",bank,0,out reason),Is.True,reason);
                Wait(()=>trial.Facilities.TryGetSnapshot(station,out _),200,"Construction");
                Wait(()=>trial.Facilities.TryGetSnapshot(station,out var working) && working.Progress>0,120,"Automatic fishing");
                var operatorId=CheckFishingPosition(trial,bank);
                log.WriteLine($"PASS early construction with 4 harvested wood, inland denial, automatic worker {operatorId} on bank {bank}");
                var active=GridWorldPersistence.CaptureForSceneReload(trial);
                var natural=active.naturalEnvironment;
                var liquid=new Liquids.LiquidSimulation(trial.Grid,new Liquids.LiquidDefinition(
                    natural.materials.Select(m=>new Liquids.LiquidMaterialDefinition(m.fluidKind,m.density)).ToArray(),
                    natural.capacityPerCell,natural.flowUnitsPerSecond,natural.stepSeconds));
                var water=active.environment.Single(e=>e.id==liquid.Id);
                string original=water.payload;
                water.payload=liquid.CaptureCheckpoint();
                void Restore(GridWorldSaveData checkpoint)
                {
                    Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(
                        JsonUtility.ToJson(checkpoint)),trial,out var copy,out var why),Is.True,why);
                    trial=copy;
                }
                Restore(active);
                Assert.That(trial.Facilities.TryGetSnapshot(station,out var before),Is.True);
                Assert.That(before.Progress,Is.GreaterThan(0));
                for(int i=0;i<20;i++) trial.Tick(.2,inputs);
                Assert.That(trial.Facilities.TryReadProductionReadiness(station,"catch-fish",out var dry),Is.True);
                Assert.That(dry.Kind,Is.EqualTo(Industry.ProductionReadinessKind.WaterBankRequired));
                Assert.That(trial.Facilities.TryGetSnapshot(station,out var paused),Is.True);
                Assert.That(paused.Progress,Is.EqualTo(before.Progress).Within(.0001));
                Assert.That(trial.Facilities.TryReadProductionBank(paused.Id,out _,out _),Is.False);
                Assert.That(paused.Inventory.Count(product),Is.Zero);
                var saved=GridWorldPersistence.CaptureForSceneReload(trial);
                Restore(saved);
                Assert.That(trial.Construction.Ground.IsBank(bank),Is.False);
                saved.environment.Single(e=>e.id==liquid.Id).payload=original;
                Restore(saved);
                Assert.That(trial.Construction.Ground.IsBank(bank),Is.True);
                Assert.That(trial.Construction.Ground.NodeSnapshots.Any(n=>n.Swims),Is.False,"Dry pool has no living fish");
                Wait(()=>trial.Facilities.TryGetSnapshot(station,out var stocked) && stocked.Inventory.Count(product)>0,150,"Restart production");
                Assert.That(Journal(station+" / "+product),Is.EqualTo(1));
                log.WriteLine($"PASS dry fixture halted work at {paused.Progress}, dry save/load and refill, no wild fish, first product and single production record");
                return trial;
            }
            throw new AssertionException("No accessible water habitat in test seeds.");
        }

        private static void VerifySurfaceOrders(GridWorld initial, CellCoord home, TextWriter log)
        {
            GridWorld Copy(GridWorld world)
            {
                string json=JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(json),
                    world,out var copy,out var reason),Is.True,reason);
                return copy;
            }
            var trial=Copy(initial);
            var ground=trial.Construction.Ground;
            var tree=ground.NodeSnapshots.Where(n=>n.DefinitionId=="surface:tree").OrderBy(n=>Math.Abs(n.Cell.X-home.X)).First();
            Assert.That(ground.TryOrderHarvest(tree.Cell,tree.Units+1),Is.False);
            Assert.That(ground.TryOrderHarvest(tree.Cell,tree.Units),Is.True);
            var inputs=host.EnvironmentInputs;
            var animals=ground.NodeSnapshots.Where(n=>n.Roams).ToArray();
            bool moved=false;
            for(int step=0;step<600;step++)
            {
                trial.Tick(.2,inputs);
                if(step%5==0 && animals.Any(n=>!ground.TryReadNode(n.Cell,out var a)||!a.Roams)) moved=true;
                if(ground.TryReadNode(tree.Cell,out var next) && next.DefinitionId=="surface:stump" && next.GrowthRemaining<597 && moved) break;
            }
            Assert.That(ground.TryReadNode(tree.Cell,out var stump),Is.True);
            log.WriteLine($"ordered={tree.Cell} result={stump.DefinitionId} growth={stump.GrowthRemaining} moved={moved}");
            Assert.That(stump.DefinitionId,Is.EqualTo("surface:stump"));
            Assert.That(stump.GrowthRemaining,Is.InRange(1d,599d));
            Assert.That(moved,Is.True);
            var restored=Copy(trial);
            Assert.That(restored.Construction.Ground.TryReadNode(tree.Cell,out var saved),Is.True);
            Assert.That(saved.GrowthRemaining,Is.EqualTo(stump.GrowthRemaining).Within(.00001));
            Assert.That(saved.OrderedUnits,Is.Zero);
            log.WriteLine("PASS order rejection / harvest / roaming / saved growth");
            GridWorld NextStage(GridWorld previous, CellCoord at, string expected, double duration)
            {
                var savedWorld=GridWorldPersistence.CaptureForSceneReload(previous);
                Assert.That(previous.Construction.Ground.TryReadNode(at,out var growingSource),Is.True);
                var row=savedWorld.construction.harvestNodes.Single(n=>n.cell.Coordinate==at && n.definition==growingSource.DefinitionId);
                row.growthElapsed=duration+1;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(savedWorld,previous,out _,out _),Is.False);
                row.growthElapsed=duration-.5;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(savedWorld,previous,out var growing,out var error),Is.True,error);
                for(int n=0;n<8;n++) growing.Tick(.2,inputs);
                Assert.That(growing.Construction.Ground.TryReadNode(at,out var result),Is.True);
                Assert.That(result.DefinitionId,Is.EqualTo("surface:"+expected));
                log.WriteLine($"PASS controlled growth boundary {row.definition} -> {expected}");
                return growing;
            }
            var young=NextStage(restored,tree.Cell,"sapling",600);
            NextStage(young,tree.Cell,"tree",1200);

            // Reuse real, reachable level ground in a separate copy. No edits to the photographed map.
            var fixture=Copy(initial);
            var field=fixture.Construction.Ground;
            var dry=Enumerable.Range(1,fixture.Grid.Width-2).Select(x=>new CellCoord(x,home.Y))
                .Where(c=>fixture.Grid.TryGetCell(c,out var cell) && cell.Area==CellArea.Exterior &&
                    fixture.Grid.TryGetCell(new CellCoord(c.X,c.Y-1),out var floor) && floor.IsNaturalTerrain &&
                    floor.Area==CellArea.Blocked && fixture.Grid.GetPlacements(c).Count==0 &&
                    !field.TryReadNode(c,out _) && !field.IsBank(c) && fixture.Liquids.DepthAt(c)==0)
                .OrderBy(c=>Math.Abs(c.X-home.X)).Take(4).ToArray();
            Assert.That(dry.Length,Is.EqualTo(4));
            Assert.That(field.TryAddNode(dry[3],"surface:fishing",2),Is.True);
            Assert.That(field.TryOrderHarvest(dry[3],2),Is.False);
            int discoveries=0;
            field.DiscoveryCompleted+=(worker,message,item,count,where)=>{
                log.WriteLine($"discovery {worker} {message} {item} x{count} {where}");
                Assert.That(where,Is.EqualTo(dry[0]));Assert.That(count,Is.EqualTo(4));
                discoveries++;
            };
            StockHuntingTrip(fixture, false);
            long rabbitId = 0;
            var expectedOrders=new[]{("ruins",4),("rabbit",1),("berry-bush",2)};
            for(int i=0;i<expectedOrders.Length;i++)
            {
                var (key,units)=expectedOrders[i];
                Assert.That(field.TryAddNode(dry[i],"surface:"+key,units),Is.True);
                Assert.That(field.TryOrderHarvest(dry[i],units),Is.True);
                if (key=="rabbit")
                {
                    Assert.That(field.TryReadWildlifeAt(dry[i],out var prey),Is.True);
                    rabbitId=prey.Wildlife.Id;
                }
                log.WriteLine($"controlled {key} {dry[i]} x{units}");
            }
            for(int n=0;n<750;n++)
            {
                fixture.Tick(.2,inputs);
                if(discoveries==1 && !field.TryReadWildlife(rabbitId,out _) && field.TryReadNode(dry[2],out var bush) && bush.DefinitionId=="surface:bare-bush")break;
            }
            Assert.That(discoveries,Is.EqualTo(1));
            Assert.That(field.TryReadWildlife(rabbitId,out _),Is.False);
            Assert.That(field.TryReadNode(dry[3],out var bank),Is.True);
            Assert.That(bank.DefinitionId,Is.EqualTo("surface:quiet-bank"));
            NextStage(fixture,dry[2],"berry-bush",600);
            log.WriteLine("PASS controlled hunt, discovery, berry harvest and dry bank rejection");
        }
    }
}
