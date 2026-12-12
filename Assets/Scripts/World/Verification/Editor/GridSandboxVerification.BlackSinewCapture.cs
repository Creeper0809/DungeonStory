using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        public static void VerifyBlackSinewContracts()
        {
            RequireBatch();
            BlackSinewContentAuthoring.EnsureAll();
            var checks = RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.BlackSinewContractTests))
                .Concat(RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.BodyTissueContractTests))).ToArray();
            File.WriteAllLines(EvidencePath("black-sinew-contracts.txt"), checks);
            Assert.That(checks.Any(row => row.StartsWith("FAIL ", StringComparison.Ordinal)), Is.False,
                string.Join("\n", checks.Where(row => row.StartsWith("FAIL ", StringComparison.Ordinal))));
            Assert.That(EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"), Is.True);
        }
        private static IEnumerator CaptureBlackSinew(VisualElement root)
        {
            bool bedsideOnly = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BEDSIDE_LAYERS") == "1";
            bool meadowCapture = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_NEAR_MEADOW") == "1";
            bool selectionCapture = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SELECTION") == "1";
            bool walkCapture = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PIXEL_WALK") == "1";
            string cargoOrder = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CARGO_LAYERS");
            bool cargoLayerCapture = cargoOrder == "front" || cargoOrder == "back";
            double captureStep = walkCapture ? 1d / 30 : .05;
            const string patient = "힘줄 수혜자", doctor = "의료진", store = "health-stock", slot = "arm:left";
            const int width = 24, height = 8, imageWidth = 1280, imageHeight = 720;
            var cells = new CellData[width * height];
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                cells[y * width + x] = new CellData(TerrainKind.Ground,
                    y == 0 ? CellArea.Blocked : x >= 2 && x <= 20 && y < 4 ? CellArea.Interior : CellArea.Exterior, isNaturalTerrain: y == 0);
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            var world = catalog.CreateWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Interior), null,
                Array.Empty<BuilderProfileSO>(), cells, new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                    Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
            var walls = new List<BoundaryEdit>();
            for (int x = 2; x <= 20; x++)
            {
                walls.Add(new BoundaryEdit(new BoundaryCoord(x, 4, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
                walls.Add(new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            }
            for (int y = 1; y < 4; y++)
            {
                walls.Add(new BoundaryEdit(new BoundaryCoord(2, y, BoundaryAxis.Vertical), new CellBoundary(y == 1 ? BoundaryKind.OpenDoor : BoundaryKind.Wall)));
                walls.Add(new BoundaryEdit(new BoundaryCoord(21, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            }
            Assert.That(world.TryChangeBoundaries(walls, out _, out var wallError), Is.True, wallError.ToString());
            Place(store, "demo-start-storage", 16);
            Place("health-bed", "medical-bed", 10);
            Place("health-table", "demo-commons-table", 5);
            Assert.That(world.Facilities.TryDepositItem(store, "item:wound-dressing", 10), Is.True);
            Assert.That(world.Facilities.TryDepositItem(store, "item:withdrawal-care", 4), Is.True);
            Assert.That(world.Facilities.TryDepositItem("health-table", "ration-plate", 12), Is.True, "Initial food must fit the real table inventory.");
            Assert.That(world.Facilities.TryDepositItem("health-table", "drinking-water", 12), Is.True, "Initial drinking water must fit the real table inventory.");
            const string bystander = "통행인";
            var people = cargoLayerCapture ? (cargoOrder == "front" ? new[] { patient, bystander, doctor } : new[] { patient, doctor, bystander }) : new[] { patient, doctor };
            for (int i = 0; i < people.Length; i++)
            {
                int person = people[i] == patient ? 0 : people[i] == doctor ? 1 : 2;
                var origin = new CharacterOriginProfile(42 + person, people[i] == doctor ? new[] { new InitialProficiency("proficiency:medicine", 400) } : Array.Empty<InitialProficiency>(), people[i], "beastfolk");
                Assert.That(world.Construction.Workforce.TryAdd(people[i], new CellCoord(meadowCapture ? (person == 0 ? 22 : 19) : person == 2 ? 11 : 7 + person, 1), 8, bodyPlanId: "body:human", origin: origin), Is.True);
                Assert.That(world.Residents.TryEnroll(people[i]), Is.True);
                Assert.That(world.TryGrantStartingEquipmentForSetup(people[i], new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt" }), Is.True);
                Assert.That(world.Residents.TrySetSchedule(people[i], 0, 24, ResidentScheduleSlot.Work), Is.True);
                foreach (string kind in ResidentWorkKinds.Supported)
                    Assert.That(world.Residents.TrySetWorkPriority(people[i], kind, 1), Is.True);
            }
            if (cargoLayerCapture) Assert.That(world.CharacterOrderCommands.TrySetDrafted(bystander, true, out _), Is.True);
            host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
            var camera = host.WorldCamera;
            var previousCameraTarget = camera.targetTexture;
            float previousAspect = camera.aspect, previousSize = camera.orthographicSize;
            Vector3 previousPosition = camera.transform.position;
            var previousUi = uiTarget;
            var overlayTarget = new RenderTexture(imageWidth, imageHeight, 24); overlayTarget.Create();
            var sceneTarget = new RenderTexture(imageWidth, imageHeight, 24); sceneTarget.Create();
            var scenePixels = new Texture2D(imageWidth, imageHeight, TextureFormat.RGBA32, false);
            var uiPixels = new Texture2D(imageWidth, imageHeight, TextureFormat.RGBA32, false);
            var timestamps = new List<double>();
            string folder = EvidencePath("black-sinew-frames"); Directory.CreateDirectory(folder);
            File.WriteAllText(EvidencePath("capture-step-seconds.txt"), captureStep.ToString("R", CultureInfo.InvariantCulture));
            using var trace = new StreamWriter(EvidencePath("black-sinew-trace.tsv"));
            trace.WriteLine("frame\trealtime\tseconds\tphase\tactive\tburden\tlocked\twalk");
            var air = new EnvironmentStepInputs(20, 70);
            double seconds = 0, phaseStart = 0, beforeTreatment = 0; int phase = -1;
            bool success = false, cancelledDuringWork = false, restoredDuringWork = false;
            bool bedsideWorkObserved = false;
            bool bedsideWorkCaptured = false;
            bool cargoOverlapCaptured = false;
            UnityEngine.InputSystem.Keyboard selectionKeyboard = null;
            bool selectionKeyHeld = false, selectionKeyObserved = false;
            Action pushSelectionKey = () =>
            {
                if (UnityEngine.InputSystem.LowLevel.InputState.currentUpdateType != UnityEngine.InputSystem.LowLevel.InputUpdateType.Dynamic) return;
                UnityEngine.InputSystem.InputSystem.QueueStateEvent(selectionKeyboard, selectionKeyHeld
                    ? new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.RightArrow)
                    : new UnityEngine.InputSystem.LowLevel.KeyboardState());
            };
            Action observeSelectionKey = () =>
            {
                if (UnityEngine.InputSystem.LowLevel.InputState.currentUpdateType == UnityEngine.InputSystem.LowLevel.InputUpdateType.Dynamic)
                    selectionKeyObserved |= selectionKeyboard.rightArrowKey.isPressed;
            };
            Vector3 cameraAfterSingle = default, cameraAfterManual = default, cameraAfterOther = default;
            var selectionChecks = new List<string>();
            var inputBackground = UnityEngine.InputSystem.InputSystem.settings.backgroundBehavior;
            var inputEditor = UnityEngine.InputSystem.InputSystem.settings.editorInputBehaviorInPlayMode;
            if (selectionCapture)
            {
                UnityEngine.InputSystem.InputSystem.settings.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
                UnityEngine.InputSystem.InputSystem.settings.editorInputBehaviorInPlayMode = UnityEngine.InputSystem.InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
                selectionKeyboard = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
                UnityEngine.InputSystem.InputSystem.onBeforeUpdate += pushSelectionKey;
                UnityEngine.InputSystem.InputSystem.onAfterUpdate += observeSelectionKey;
            }
            bool walkingToBedObserved = false, inBedObserved = false;
            using var bedsideTrace = bedsideOnly ? new StreamWriter(EvidencePath("bedside-arrival.tsv")) : null;
            bedsideTrace?.WriteLine("frame\tseconds\trescuePhase\tdowned");
            try
            {
                uiTarget = overlayTarget; capturedPanel.targetTexture = overlayTarget;
                camera.targetTexture = sceneTarget; camera.aspect = imageWidth / (float)imageHeight;
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(cargoLayerCapture ? 12 : bedsideOnly ? 9 : 12, 3, -10));
                camera.orthographicSize = bedsideOnly ? 3 : 5;
                for (int i = 0; i < 15; i++) yield return null;
                if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CONTACT_SHADOWS")=="1")
                {
                    CheckContactShadows(people.Length);
                    File.WriteAllText(EvidencePath("contact-shadow-checks.txt"),"PASS upright actors and three floor furnishings have batched contact shadows.\n");
                }
                // Keep evidence of spatial tile bounds without overriding production rendering.
                var facilityMaps = host.GetComponentsInChildren<UnityEngine.Tilemaps.TilemapRenderer>(true)
                    .Where(renderer => renderer.transform.parent.name == "Facility sprite layers").ToArray();
                File.WriteAllLines(EvidencePath("facility-culling-before.txt"), facilityMaps.Select(renderer => renderer.name + " " + renderer.bounds));
                CaptureFrame(EvidencePath("facility-culling-before.png"));
                if (meadowCapture)
                {
                    var layers = host.GetComponentsInChildren<SpriteRenderer>(true)
                        .Where(r => r.sprite && r.sprite.name == "near-meadow").ToArray();
                    Assert.That(layers.Length, Is.GreaterThan(0), "Actual world must render the authored near meadow.");
                    foreach (var layer in layers)
                    {
                        Assert.That(layer.sortingOrder, Is.LessThan(0));
                        Assert.That(layer.sprite.texture.filterMode, Is.EqualTo(FilterMode.Point));
                        Assert.That(layer.sprite.pixelsPerUnit, Is.EqualTo(64));
                    }
                    camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(20,2.5f,-10));
                    camera.orthographicSize = 3;
                    for (int i = 0; i < 10; i++) yield return null;
                    CaptureFrame(EvidencePath("near-meadow-game.png"));
                    float layerX = layers[0].transform.position.x, cameraX = camera.transform.position.x;
                    camera.transform.position += Vector3.right * 3;
                    for (int i = 0; i < 10; i++) yield return null;
                    Assert.That(layers[0].transform.position.x-layerX,
                        Is.EqualTo((camera.transform.position.x-cameraX)*.24f).Within(.03f), "Existing parallax must move the bank and shrubs together.");
                    CaptureFrame(EvidencePath("near-meadow-pan.png"));
                    camera.orthographicSize = 4.5f;
                    for (int i = 0; i < 10; i++) yield return null;
                    CaptureFrame(EvidencePath("near-meadow-wide.png"));
                    camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(23,5.5f,-10));
                    camera.orthographicSize = 6.5f;
                    for (int i = 0; i < 10; i++) yield return null;
                    CaptureFrame(EvidencePath("backdrop-overview.png"));
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SURFACE_DEPTH") == "1")
                    {
                        camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(20,2.5f,-10));
                        camera.orthographicSize = 3;
                        for (int i = 0; i < 10; i++) yield return null;
                        var wallMap = host.GetComponentsInChildren<UnityEngine.Tilemaps.Tilemap>(true).Single(m => m.name == "Wall");
                        Assert.That(wallMap.HasTile(new Vector3Int(21,3,1)), Is.True, "Wall end must meet the front of the floor.");
                        Assert.That(wallMap.HasTile(new Vector3Int(21,6,1)), Is.False, "Continuous walls must not repeat a projecting foot.");
                        CaptureFrame(EvidencePath("wall-ground-junction.png"));
                        var edge = new BoundaryCoord(21,1,BoundaryAxis.Vertical);
                        Assert.That(world.TryChangeBoundaries(new[] {new BoundaryEdit(edge,new CellBoundary(BoundaryKind.ClosedDoor))},out _,out var depthError),Is.True,depthError.ToString());
                        for (int i = 0; i < 10; i++) yield return null;
                        Assert.That(wallMap.HasTile(new Vector3Int(21,3,1)),Is.False,"Changing a wall to a door must remove its foot.");
                        CaptureFrame(EvidencePath("door-closed.png"));
                        Assert.That(world.TryChangeBoundaries(new[] {new BoundaryEdit(edge,new CellBoundary(BoundaryKind.OpenDoor))},out _,out depthError),Is.True,depthError.ToString());
                        for (int i = 0; i < 10; i++) yield return null;
                        CaptureFrame(EvidencePath("door-open.png"));
                        Assert.That(wallMap.HasTile(new Vector3Int(21,6,0)),Is.False,"Wall imagery must not remain inside the tall doorway.");
                        Assert.That(wallMap.HasTile(new Vector3Int(21,6,1)),Is.False,"A wall foot must not hang inside the doorway.");
                        string travelFrames = EvidencePath("surface-walk-frames");Directory.CreateDirectory(travelFrames);
                        Assert.That(world.CharacterOrderCommands.TrySetDrafted(patient,true,out var depthReason),Is.True,depthReason);
                        int travelFrame = 0;
                        foreach (int destination in new[]{18,22})
                        {
                            Assert.That(world.CharacterOrderCommands.TryIssue(patient,new OrderTarget("tactics",destination+":1","move"),out depthReason),Is.True,depthReason);
                            bool arrived=false;
                            for(int step=0;step<160;step++)
                            {
                                world.Tick(.05,air);yield return null;
                                CaptureFrame(Path.Combine(travelFrames,(travelFrame++).ToString("D4")+".png"));
                                Assert.That(world.Construction.Workforce.TryReadWorker(patient,out var worker),Is.True);
                                if(worker.Cell==new CellCoord(destination,1)) {arrived=true;break;}
                            }
                            Assert.That(arrived,Is.True,"Actual move order must reach "+destination);
                            for(int step=0;step<10;step++) {world.Tick(.05,air);yield return null;CaptureFrame(Path.Combine(travelFrames,(travelFrame++).ToString("D4")+".png"));}
                        }
                        Assert.That(world.TryChangeBoundaries(new[] {new BoundaryEdit(edge,new CellBoundary(BoundaryKind.Wall))},out _,out depthError),Is.True,depthError.ToString());
                        for (int i=0;i<10;i++) yield return null;
                        Assert.That(wallMap.HasTile(new Vector3Int(21,6,0)),Is.True,"Removing the door restores the upper wall.");
                        Assert.That(wallMap.HasTile(new Vector3Int(21,3,1)),Is.True,"Restoring the wall restores its grounded foot.");
                        File.WriteAllText(EvidencePath("surface-depth-checks.txt"),"PASS wall end/stacked wall/removal/restoration; closed/open door without wall intrusion; actual movement outside→inside→outside. Captures sample .05 simulation seconds (20fps).\n");
                    }
                    File.WriteAllLines(EvidencePath("near-meadow-checks.txt"),new[] {
                        "PASS authored near meadow renders through existing world backdrop",
                        "PASS Point filtering and 64 PPU; backdrop behind gameplay",
                        "PASS existing 0.76 parallax moves bank and shrubs together",
                        "CAPTURE interior/exterior edge, horizontal pan and wide view"
                    });
                    yield break;
                }
                SelectPatient();
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CAMERA_ZOOM") == "1")
                {
                    var zoomCheck = CaptureCameraZoom(root, CaptureFrame);
                    while (zoomCheck.MoveNext()) yield return zoomCheck.Current;
                    yield break;
                }
                Assert.That(world.Medicine.TryRequest("surgery:fit-black-sinew", patient, slot, out var reason), Is.True, reason);
                if (bedsideOnly)
                {
                    Assert.That(world.Medicine.TryReadRescue(patient, out var waiting), Is.True);
                    Assert.That(waiting.Phase, Is.EqualTo(RescuePhase.Waiting));
                    Assert.That(world.Bodies.TryReadVitals(patient, out var waitingVitals) && !waitingVitals.IsDowned, Is.True);
                    yield return null;
                    CaptureFrame(EvidencePath("bedside-waiting.png"));
                }
                for (int frame = 0; frame < 10000; frame++)
                {
                    double started = Time.realtimeSinceStartupAsDouble;
                    world = host.World; world.Tick(captureStep, air); seconds += captureStep;
                    if (selectionCapture)
                    {
                        if (frame == 120)
                        {
                            cameraAfterSingle = camera.transform.position; Click("colonist-" + doctor);
                        }
                        if (frame == 122)
                        {
                            Assert.That(camera.transform.position, Is.EqualTo(cameraAfterSingle));
                            selectionChecks.Add("PASS single portrait click selects without camera movement");
                        }
                        if (frame == 160 || frame == 430) DoubleClick("colonist-" + doctor);
                        if (frame == 220)
                        {
                            Assert.That((camera.transform.position-cameraAfterSingle).sqrMagnitude, Is.GreaterThan(.01f));
                            selectionChecks.Add("PASS double portrait click moves camera to travelling clinician");
                        }
                        if (frame == 380) selectionKeyHeld = true;
                        if (frame == 390)
                        {
                            selectionKeyHeld = false;
                            Assert.That(selectionKeyObserved,Is.True,"Synthetic keyboard must be processed in the actual Dynamic input update.");
                        }
                        if (frame == 395) cameraAfterManual = camera.transform.position;
                        if (frame == 420)
                        {
                            Assert.That(camera.transform.position, Is.EqualTo(cameraAfterManual));
                            selectionChecks.Add("PASS actual keyboard camera movement stops following and remains stopped after release");
                        }
                        if (frame == 440) { cameraAfterOther = camera.transform.position; Click("colonist-" + patient); }
                        if (frame == 470)
                        {
                            Assert.That(camera.transform.position, Is.EqualTo(cameraAfterOther));
                            selectionChecks.Add("PASS selecting another resident stops following without camera movement");
                        }
                        if (frame == 480) camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(9,3,-10));
                    }
                    bool installed = world.Bodies.TryReadImplantActivation(patient, slot, out var activation);
                    if (bedsideOnly)
                    {
                        Assert.That(world.Bodies.TryReadVitals(patient, out var observedVitals), Is.True);
                        if (world.Medicine.TryReadRescue(patient, out var observedRescue))
                        {
                            bedsideTrace.WriteLine($"{frame}\t{seconds:R}\t{observedRescue.Phase}\t{observedVitals.IsDowned}");
                            walkingToBedObserved |= observedRescue.Phase == RescuePhase.WalkingToBed;
                            inBedObserved |= observedRescue.Phase == RescuePhase.InBed;
                        }
                        if (world.Medicine.TryRead(patient, out var bedside) && bedside.Progress > .05)
                            bedsideWorkObserved = true;
                        if (installed)
                        {
                            Assert.That(bedsideWorkObserved, Is.True, "Capture must include actual bedside work.");
                            Assert.That(walkingToBedObserved && inBedObserved, Is.True, "Patient must walk to the bed before bedside treatment.");
                            if (cargoLayerCapture) Assert.That(cargoOverlapCaptured, Is.True, "Actual loaded clinician must overlap the other actor.");
                            yield return null;
                            CaptureFrame(EvidencePath("bedside-completed.png"));
                            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_RAISED_COVERS")=="1")
                            {
                                CheckRaisedCover(true);
                                for(int exitFrame=0;exitFrame<60;exitFrame++)
                                {
                                    world.Tick(captureStep,air);yield return null;
                                    CaptureFrame(Path.Combine(folder,(frame+exitFrame).ToString("D4")+".png"));
                                }
                                Assert.That(world.Medicine.TryReadRescue(patient,out _),Is.False,"Completed care releases the patient through the normal medical tick.");
                                CheckRaisedCover(false);CaptureFrame(EvidencePath("bedside-vacated.png"));
                                File.AppendAllText(EvidencePath("raised-cover-checks.txt"),"PASS actual departure restores flat cover.\n");
                            }
                            success = true;
                            break;
                        }
                    }
                    if (phase == -1 && seconds >= 3)
                    {
                        Assert.That(installed, Is.False, "A queued surgery without its component must not alter the healthy arm.");
                        Assert.That(world.Medicine.TryCancel(patient), Is.True);
                        Assert.That(world.Facilities.TryDepositItem(store, "item:black-sinew", 1), Is.True);
                        Assert.That(world.Medicine.TryRequest("surgery:fit-black-sinew", patient, slot, out reason), Is.True, reason);
                        phase = 0;
                    }
                    if (!bedsideOnly && phase == 0 && world.Medicine.TryRead(patient, out var operation) && operation.Progress > .15)
                    {
                        if (!cancelledDuringWork)
                        {
                            Assert.That(world.Medicine.TryCancel(patient), Is.True);
                            Assert.That(world.Medicine.TryRead(patient, out _), Is.False);
                            Assert.That(world.Bodies.TryReadPart(patient, slot, out var untouched) && untouched.ImplantId == null && !untouched.Missing, Is.True);
                            cancelledDuringWork = true; phase = -2;
                            File.WriteAllText(EvidencePath("black-sinew-work-cancel.txt"), $"PASS cancelled actual work at progress={operation.Progress:R}; healthy arm unchanged.\n");
                        }
                        else if (!restoredDuringWork)
                        {
                            var saved = GridWorldPersistence.CaptureForSceneReload(world);
                            File.WriteAllText(EvidencePath("black-sinew-operating.json"), JsonUtility.ToJson(saved, true));
                            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(saved)), world, out var loaded, out reason), Is.True, reason);
                            Assert.That(loaded.Medicine.TryRead(patient, out var resumed), Is.True);
                            Assert.That(resumed.Progress, Is.EqualTo(operation.Progress).Within(1e-8));
                            host.ReplaceWorld(loaded, host.Coordinates); world = loaded; SelectPatient(); restoredDuringWork = true;
                        }
                    }
                    if (phase == -2 && world.Facilities.TryGetSnapshot(store, out var returned) && returned.Inventory.Count("item:black-sinew") == 1)
                    {
                        Assert.That(world.Construction.TryWithdrawSupply(store, "item:black-sinew", 1), Is.True, "Cancelled operation must release the returned material.");
                        Assert.That(world.Facilities.TryDepositItem(store, "item:black-sinew", 1), Is.True);
                        File.AppendAllText(EvidencePath("black-sinew-work-cancel.txt"), "PASS exactly one component returned and could be withdrawn; no remaining reservation.\n");
                        Assert.That(world.Medicine.TryRequest("surgery:fit-black-sinew", patient, slot, out reason), Is.True, reason); phase = 0;
                    }
                    if (phase == 0 && installed && !world.Medicine.HasRequest(patient) &&
                        world.CharacterOrderCommands.TrySetDrafted(patient, true, out _))
                    {
                        Assert.That(cancelledDuringWork && restoredDuringWork, Is.True);
                        Assert.That(world.Facilities.TryGetSnapshot(store, out var consumed) && consumed.Inventory.Count("item:black-sinew") == 0, Is.True);
                        Assert.That(world.Residents.GetRecentActivity(patient).Count(e => e.Description.Contains("검은 힘줄 이식 완료")), Is.EqualTo(1));
                        Assert.That(activation.Active, Is.False); SaveDemoGame("black-sinew-installed.png");
                        Assert.That(world.CharacterOrderCommands.TryIssue(patient, new OrderTarget("tactics", "8:1", "move"), out reason), Is.True, reason);
                        phase = 1; phaseStart = seconds;
                    }
                    if (phase == 1 && seconds - phaseStart >= 2)
                    {
                        Click("implant-activation");
                        Assert.That(world.Bodies.TryReadImplantActivation(patient, slot, out activation) && activation.Active, Is.True);
                        Assert.That(world.CharacterOrderCommands.TryIssue(patient, new OrderTarget("tactics", "18:1", "move"), out reason), Is.True, reason);
                        phase = 2;
                    }
                    if (phase == 2 && activation.Burden >= 30)
                    {
                        SaveDemoGame("black-sinew-warning.png"); phase = 3;
                    }
                    if (phase == 3 && activation.Burden >= 60)
                    {
                        SaveDemoGame("black-sinew-severe.png");
                        var save = GridWorldPersistence.Capture(world);
                        File.WriteAllText(EvidencePath("black-sinew-active.json"), JsonUtility.ToJson(save, true));
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(save)), world, out var loaded, out reason), Is.True, reason);
                        host.ReplaceWorld(loaded, host.Coordinates); world = loaded; SelectPatient(); phase = 4;
                    }
                    if (phase == 4 && activation.Locked)
                    {
                        Assert.That(activation.Active, Is.False); SaveDemoGame("black-sinew-cutoff.png");
                        Assert.That(world.CharacterOrderCommands.TrySetDrafted(patient, false, out reason), Is.True, reason);
                        Assert.That(world.Bodies.TryChangeImplantActivation(patient, slot, true), Is.False);
                        var save = GridWorldPersistence.Capture(world);
                        File.WriteAllText(EvidencePath("black-sinew-locked.json"), JsonUtility.ToJson(save, true));
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(save)), world, out var loaded, out reason), Is.True, reason);
                        host.ReplaceWorld(loaded, host.Coordinates); world = loaded; SelectPatient();
                        phase = 5; phaseStart = seconds;
                    }
                    if (phase == 5)
                    {
                        Assert.That(world.Medicine.TryRequest("treatment:black-sinew-exposure", patient, "torso", out reason), Is.True, reason);
                        Assert.That(world.Medicine.TryRequest("treatment:black-sinew-exposure", patient, "torso", out _), Is.False);
                        Assert.That(world.Medicine.TryCancel(patient), Is.True);
                        Assert.That(world.Bodies.TryReadImplantActivation(patient, slot, out activation), Is.True);
                        Assert.That(world.Facilities.TryGetSnapshot(store, out var afterCancel), Is.True);
                        Assert.That(afterCancel.Inventory.Count("item:withdrawal-care"), Is.EqualTo(4));
                        beforeTreatment = activation.Burden; phaseStart = seconds;
                        Assert.That(world.Medicine.TryRequest("treatment:black-sinew-exposure", patient, "torso", out reason), Is.True, reason);
                        phase = 6;
                    }
                    if (phase == 6 && !world.Medicine.HasRequest(patient))
                    {
                        File.WriteAllLines(EvidencePath("black-sinew-patient-journal.txt"), world.Residents.GetRecentActivity(patient).Select(entry => entry.Description));
                        Assert.That(world.Bodies.TryReadImplantActivation(patient, slot, out activation), Is.True);
                        Assert.That(activation.Burden, Is.EqualTo(Math.Max(0, beforeTreatment - 20 - (seconds - phaseStart) * .1)).Within(.02));
                        SaveDemoGame("black-sinew-treated.png");
                        Assert.That(world.Medicine.TryRequest("surgery:remove-black-sinew", patient, slot, out reason), Is.True, reason);
                        phase = 7;
                    }
                    if (phase == 7 && !world.Medicine.HasRequest(patient))
                    {
                        Assert.That(world.Bodies.TryReadPart(patient, slot, out var arm) && !arm.Missing && arm.ImplantId == null, Is.True);
                        Assert.That(world.Bodies.ImplantExposureCount(patient), Is.EqualTo(1));
                        Assert.That(world.Facilities.TryGetSnapshot(store, out var afterCare), Is.True);
                        Assert.That(afterCare.Inventory.Count("item:withdrawal-care"), Is.EqualTo(2));
                        Assert.That(world.Bodies.TryReadImplantExposure(patient, 0, out var residual), Is.True);
                        var saved = GridWorldPersistence.CaptureForSceneReload(world);
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(saved)), world, out var loaded, out reason), Is.True, reason);
                        Assert.That(loaded.Bodies.TryReadImplantExposure(patient, 0, out var resumed) && resumed.Burden == residual.Burden, Is.True);
                        Assert.That(loaded.Bodies.TryReadPart(patient, slot, out var restoredArm) && restoredArm.ImplantId == null && !restoredArm.Missing, Is.True);
                        host.ReplaceWorld(loaded, host.Coordinates); world = loaded; SelectPatient();
                        SaveDemoGame("black-sinew-removed.png"); phase = 8; phaseStart = seconds;
                    }
                    if (phase == 8 && seconds - phaseStart >= 2)
                    { SaveDemoGame("black-sinew-result.png"); success = true; }
                    world.Bodies.TryReadCapacity(patient, "capacity:walking", out double walking);
                    trace.WriteLine($"{frame}\t{started:R}\t{seconds:R}\t{phase}\t{activation.Active}\t{activation.Burden:R}\t{activation.Locked}\t{walking:R}"); trace.Flush();
                    yield return null;
                    CaptureFrame(Path.Combine(folder, frame.ToString("D4") + ".png"));
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_RAISED_COVERS")=="1" && (frame==10 || frame==90))
                    {
                        CheckRaisedCover(frame==90);
                        File.AppendAllText(EvidencePath("raised-cover-checks.txt"),frame==10 ? "PASS waiting/reserved bed keeps flat cover.\n" : "PASS actual lying patient raises cover.\n");
                    }
                    if (selectionCapture && (frame == 100 || frame == 140 || frame == 260 || frame == 400 || frame == 500))
                        CaptureFrame(EvidencePath("selection-" + frame + ".png"));
                    if (cargoLayerCapture && !cargoOverlapCaptured && world.Construction.Workforce.TryReadWorker(doctor, out var carrier) && carrier.Bag.CountedTotal > 0)
                    {
                        float x = carrier.Cell.X + (carrier.NextCell.HasValue ? (carrier.NextCell.Value.X - carrier.Cell.X) * carrier.TravelFraction : 0);
                        if (Mathf.Abs(x - 11) < .25f)
                        {
                            CaptureFrame(EvidencePath("cargo-overlap.png"));
                            File.WriteAllText(EvidencePath("cargo-overlap.txt"), $"PASS actual loaded clinician; order={cargoOrder}; frame={frame}; x={x:R}; units={carrier.Bag.CountedTotal}\n");
                            cargoOverlapCaptured = true;
                        }
                    }
                    if (bedsideOnly && bedsideWorkObserved && !bedsideWorkCaptured)
                    {
                        CaptureFrame(EvidencePath("bedside-working.png")); bedsideWorkCaptured = true;
                        if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CONTACT_SHADOWS")=="1")
                        {
                            CheckContactShadows(people.Length-1);
                            File.AppendAllText(EvidencePath("contact-shadow-checks.txt"),"PASS lying patient has no floating ground shadow; clinician and furniture retain shadows.\n");
                        }
                    }
                    timestamps.Add(Time.realtimeSinceStartupAsDouble);
                    if (success) break;
                    while (Time.realtimeSinceStartupAsDouble - started < captureStep)
                    { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
                }
                Assert.That(success, Is.True, "Actual installation, opening, warning, severe threshold and cutoff must complete.");
                File.WriteAllText(EvidencePath("black-sinew-outcome.txt"), bedsideOnly
                    ? "PASS actual clinician approach, occupied bedside procedure and completion; visual layer capture only. Other sinew checks not rerun.\n"
                    : "PASS actual authored installation and real health UI activation, warning, severe burden, cutoff, active/locked JSON restore, duplicate request rejection, in-progress surgery cancellation with one returned/released component, in-progress surgery JSON restore with single completion, real material-consuming exposure treatment, healthy-host removal and residual exposure JSON restore.\nCapture game advance=.05 seconds/frame; encode20fps; actual timestamps retained. This is functional capture, not Player performance evidence.\n");
                File.WriteAllLines(EvidencePath("black-sinew-patient-journal.txt"), world.Residents.GetRecentActivity(patient).Select(entry => entry.Description));
                if (selectionCapture)
                {
                    Assert.That(selectionChecks.Count, Is.EqualTo(4));
                    File.WriteAllLines(EvidencePath("selection-checks.txt"),selectionChecks);
                }
            }
            finally
            {
                host.SetSimulationSpeed(0);
                File.WriteAllLines(Path.Combine(folder, "timestamps.txt"), timestamps.Select(t => t.ToString("R", CultureInfo.InvariantCulture)));
                uiTarget = previousUi; capturedPanel.targetTexture = previousUi;
                if (selectionKeyboard != null)
                {
                    UnityEngine.InputSystem.InputSystem.onBeforeUpdate -= pushSelectionKey;
                    UnityEngine.InputSystem.InputSystem.onAfterUpdate -= observeSelectionKey;
                    UnityEngine.InputSystem.InputSystem.RemoveDevice(selectionKeyboard);
                    UnityEngine.InputSystem.InputSystem.settings.backgroundBehavior = inputBackground;
                    UnityEngine.InputSystem.InputSystem.settings.editorInputBehaviorInPlayMode = inputEditor;
                }
                camera.targetTexture = previousCameraTarget; camera.aspect = previousAspect;
                camera.orthographicSize = previousSize; camera.transform.position = previousPosition;
                sceneTarget.Release(); overlayTarget.Release();
                UnityEngine.Object.DestroyImmediate(sceneTarget); UnityEngine.Object.DestroyImmediate(overlayTarget);
                UnityEngine.Object.DestroyImmediate(scenePixels); UnityEngine.Object.DestroyImmediate(uiPixels);
            }
            void Place(string id, string definition, int x) => Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, 1), 0, out var reason), Is.True, reason);
            void Click(string name)
            {
                var button = root.Q<Button>(name); Assert.That(button, Is.Not.Null, name);
                using var submit = NavigationSubmitEvent.GetPooled(); submit.target = button; button.SendEvent(submit);
            }
            void DoubleClick(string name)
            {
                var button = root.Q<Button>(name); Assert.That(button, Is.Not.Null);
                using var click = ClickEvent.GetPooled();
                typeof(ClickEvent).GetProperty("clickCount").SetValue(click,2);
                typeof(ClickEvent).GetProperty("button").SetValue(click,0);
                click.target = button; button.SendEvent(click);
            }
            void SelectPatient()
            {
                Click("colonist-" + patient); Click("inspect-tab-health");
                root.Q<Toggle>("medical-expanded").value = true;
                root.Q<DropdownField>("body-part").value = slot;
            }
            void CheckRaisedCover(bool expected)
            {
                int count=0;
                foreach(var map in UnityEngine.Object.FindObjectsByType<UnityEngine.Tilemaps.Tilemap>(FindObjectsSortMode.None))
                    foreach(var cell in map.cellBounds.allPositionsWithin)
                        if(map.GetSprite(cell)?.name.EndsWith("__occupiedForeground",StringComparison.Ordinal)==true)count++;
                Assert.That(count,Is.EqualTo(expected?1:0),"Cover follows actual rendered lying pose, not reservation.");
            }

            void CheckContactShadows(int actors)
            {
                int peopleCount=0,furnitureCount=0;
                foreach(var filter in host.GetComponentsInChildren<MeshFilter>())
                {
                    if(!filter.GetComponent<MeshRenderer>().enabled)continue;
                    if(filter.name=="Character contact shadows")peopleCount+=filter.sharedMesh.GetSubMesh(0).indexCount/36;
                    if(filter.name=="Furniture contact shadows")furnitureCount+=filter.sharedMesh.GetSubMesh(0).indexCount/36;
                }
                Assert.That(peopleCount,Is.EqualTo(actors),"Only standing characters receive foot shadows.");
                Assert.That(furnitureCount,Is.EqualTo(3),"All three floor furnishings receive shadows.");
            }
            void CaptureFrame(string path)
            {
                camera.targetTexture = sceneTarget; camera.Render();
                ClearDemoUiTarget(); RenderOffscreenPanels();
                var previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = sceneTarget; scenePixels.ReadPixels(new Rect(0, 0, imageWidth, imageHeight), 0, 0, false);
                    RenderTexture.active = overlayTarget; uiPixels.ReadPixels(new Rect(0, 0, imageWidth, imageHeight), 0, 0, false);
                    var scene = scenePixels.GetRawTextureData<Color32>(); var overlay = uiPixels.GetRawTextureData<Color32>();
                    for (int i = 0; i < scene.Length; i++)
                    {
                        var a = overlay[i]; var b = scene[i]; int inverse = 255 - a.a;
                        scene[i] = new Color32((byte)((a.r * a.a + b.r * inverse) / 255),
                            (byte)((a.g * a.a + b.g * inverse) / 255), (byte)((a.b * a.a + b.b * inverse) / 255), 255);
                    }
                    scenePixels.Apply(false); File.WriteAllBytes(path, scenePixels.EncodeToPNG());
                }
                finally { RenderTexture.active = previous; }
            }
        }
    }
}
