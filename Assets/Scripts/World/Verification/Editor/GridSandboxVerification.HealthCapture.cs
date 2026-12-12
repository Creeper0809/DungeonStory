using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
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
        private static IEnumerator CaptureHealthExpansion(VisualElement root)
        {
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_HEALTH_NOTIFICATIONS") == "1")
            {
                var notifications = CaptureUrgentPregnancyNotifications(root);
                try { while (notifications.MoveNext()) yield return notifications.Current; }
                finally { (notifications as IDisposable)?.Dispose(); }
                yield break;
            }
            const string donor = "공여자", recipient = "수혜자", doctor = "의료진", store = "health-stock";
            const string slot = "lung:left", organ = "item:preserved-left-lung";
            const string extract = "surgery:extract-left-lung", implant = "surgery:implant-left-lung";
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
            for (int x = 2; x <= 20; x++) walls.Add(new BoundaryEdit(new BoundaryCoord(x, 4, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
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
            Assert.That(world.Facilities.TryDepositItem("health-table", "ration-plate", 12), Is.True, "Initial food must fit the real table inventory.");
            Assert.That(world.Facilities.TryDepositItem("health-table", "drinking-water", 12), Is.True, "Initial drinking water must fit the real table inventory.");
            var people = new[] { donor, recipient, doctor };
            for (int i = 0; i < people.Length; i++)
            {
                Assert.That(world.Construction.Workforce.TryAdd(people[i], new CellCoord(7 + i, 1), 8, bodyPlanId: "body:human"), Is.True);
                Assert.That(world.Residents.TryEnroll(people[i]), Is.True);
                Assert.That(world.Residents.TrySetSchedule(people[i], 0, 24, ResidentScheduleSlot.Work), Is.True);
                foreach (string kind in ResidentWorkKinds.Supported)
                    Assert.That(world.Residents.TrySetWorkPriority(people[i], kind, kind == ResidentWorkKinds.Hauling ? 1 : 0), Is.True);
            }
            Assert.That(world.Bodies.TryReadPart(donor, slot, out var donorLung), Is.True);
            Assert.That(world.Bodies.TryInjure(donor, slot, donorLung.MaxHealth * .4), Is.True);
            Assert.That(world.Bodies.TrySever(recipient, slot), Is.True);
            Assert.That(world.Medicine.Procedures.Any(p => p.Id == extract), Is.True, "Authored extraction must be in DemoCatalog.");
            Assert.That(world.Medicine.Procedures.Any(p => p.Id == implant), Is.True, "Authored implantation must be in DemoCatalog.");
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
            var physical = new List<ItemInstanceView>();
            var grafts = new List<BodyGraftSnapshot>();
            var timestamps = new List<double>();
            string folder = EvidencePath("health-expansion-frames"); Directory.CreateDirectory(folder);
            string tracePath = EvidencePath("health-expansion-trace.tsv");
            using var trace = new StreamWriter(tracePath);
            trace.WriteLine("frame\trealtime\tgameSeconds\tphase\tdonorMissing\trecipientMissing\tphysical\tworkers\tmedical");
            double gameSeconds = 0, completedAt = -1;
            string instance = null, identity = null;
            int phase = 0;
            bool restored = false, success = false;
            var air = new EnvironmentStepInputs(20, 70);
            try
            {
                uiTarget = overlayTarget; capturedPanel.targetTexture = overlayTarget;
                camera.targetTexture = sceneTarget; camera.aspect = imageWidth / (float)imageHeight;
                // Leave the right-hand real inspector clear of the small operating ward.
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(12, 3, -10));
                camera.orthographicSize = 5;
                for (int i = 0; i < 15; i++) yield return null;
                SelectPatient(donor);
                for (int i = 0; i < 8; i++) yield return null;
                SaveDemoGame("health-expansion-before.png");
                Assert.That(host.World.Medicine.TryRequest(extract, donor, slot, out string requestError), Is.True, requestError);
                // Actual authored movement and work completed near 79s in the first film;
                // retain its two-second result shot within the same bounded capture.
                for (int frame = 0; frame < 2250; frame++)
                {
                    double started = Time.realtimeSinceStartupAsDouble;
                    host.World.Tick(.04, air); gameSeconds += .04;
                    world = host.World;
                    if (!restored && world.Medicine.TryRead(donor, out var active) && active.Progress >= .2)
                    {
                        var saved = GridWorldPersistence.Capture(world);
                        string json = JsonUtility.ToJson(saved, true);
                        File.WriteAllText(EvidencePath("health-expansion-mid-surgery.json"), json);
                        var roundTrip = JsonUtility.FromJson<GridWorldSaveData>(json);
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(roundTrip, world, out var loaded, out var restoreError), Is.True, restoreError);
                        host.ReplaceWorld(loaded, host.Coordinates); world = loaded; restored = true;
                        SelectPatient(donor);
                    }
                    world.IndividualItems.Collect(null, physical);
                    var organs = physical.Where(p => p.Item == organ).ToArray();
                    Assert.That(organs.Length, Is.LessThanOrEqualTo(1), "One extraction cannot duplicate its organ.");
                    if (phase == 0 && organs.Length == 1)
                    {
                        var tissue = GridWorldPersistence.Capture(world).medical.tissues.Single();
                        instance = tissue.instance; identity = tissue.tissue;
                        Assert.That(tissue.donor, Is.EqualTo(donor));
                        Assert.That(tissue.health, Is.LessThan(1));
                        Assert.That(Missing(donor), Is.True);
                        phase = 1;
                        SaveDemoGame("health-expansion-extracted.png");
                    }
                    if (phase == 1 && world.IndividualItems.TryRead(instance, out var returned) &&
                        returned.Container == IndividualContainerKey.Facility(store) && !returned.Reserved)
                    {
                        SaveDemoGame("health-expansion-stored.png");
                        Assert.That(world.Medicine.TryRequest(implant, recipient, slot, out requestError), Is.True, requestError);
                        phase = 2; SelectPatient(recipient);
                    }
                    if (phase == 2 && !Missing(recipient) && !world.Medicine.HasRequest(recipient))
                    {
                        world.Bodies.CollectGrafts(recipient, grafts);
                        var graft = grafts.Single(g => g.Slot == slot);
                        Assert.That(graft.TissueId, Is.EqualTo(identity)); Assert.That(graft.Donor, Is.EqualTo(donor));
                        Assert.That(world.IndividualItems.TryRead(instance, out _), Is.False);
                        Assert.That(GridWorldPersistence.Capture(world).medical.tissues, Is.Empty);
                        completedAt = gameSeconds; phase = 3;
                    }
                    string medical = string.Join(";", people.Select(id => world.Medicine.TryRead(id, out var order)
                        ? id + ":" + order.Label + ":" + order.ClinicianId + ":" + order.Progress.ToString("F3", CultureInfo.InvariantCulture) : id + ":idle"));
                    trace.WriteLine(string.Join("\t", frame, started.ToString("R", CultureInfo.InvariantCulture),
                        gameSeconds.ToString("R", CultureInfo.InvariantCulture), phase, Missing(donor), Missing(recipient),
                        string.Join(";", organs.Select(p => $"{p.Id}:{p.Container}:reserved={p.Reserved}:preservation={p.Preservation:R}")),
                        string.Join(";", world.Construction.Workforce.WorkerSnapshots.Select(w => $"{w.Id}:{w.Cell}:{w.Stage}:dressings={w.Bag.Count("item:wound-dressing")}")), medical));
                    trace.Flush();
                    yield return null;
                    CaptureFrame(Path.Combine(folder, frame.ToString("D4") + ".png"));
                    timestamps.Add(Time.realtimeSinceStartupAsDouble);
                    if (phase == 3 && gameSeconds - completedAt >= 2) { success = true; break; }
                    while (Time.realtimeSinceStartupAsDouble - started < .04)
                    { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
                }
                Assert.That(restored, Is.True, "The actual running procedure must survive one complete JSON save/restore.");
                Assert.That(success, Is.True, "Residents must finish extraction, return to storage, collection and implantation, including the result shot, within 90 game seconds.");
                SaveDemoGame("health-expansion-result.png");
                File.WriteAllText(EvidencePath("health-expansion-final.json"), JsonUtility.ToJson(GridWorldPersistence.Capture(host.World), true));
                double duration = timestamps.Count > 1 ? timestamps[timestamps.Count - 1] - timestamps[0] : 0;
                File.WriteAllText(EvidencePath("health-expansion-outcome.txt"),
                    "PASS actual authored DemoCatalog lung extraction, ordinary individual return/pickup, implantation and JSON mid-operation restore.\n" +
                    "Fixture: 24x8, floor y0, actors y1, 3 residents, one medical bed, one store, one shared dining table; 10 dressings, 12 rations, 12 drinking-water.\n" +
                    "All frames composite the real world camera and transparent real HUD; no synthesized game state or UI.\n" +
                    $"TissueId={identity}\nPhysicalInstance={instance}\nFrames={timestamps.Count}\nActualMeanFps={(duration > 0 ? (timestamps.Count - 1) / duration : 0):R}\n" +
                    "Game advance=.04 seconds/captured frame; use timestamps for playback timing. Capture cadence is evidence, not a Player performance measurement.\n");
            }
            finally
            {
                host.SetSimulationSpeed(0);
                File.WriteAllLines(Path.Combine(folder, "timestamps.txt"), timestamps.Select(t => t.ToString("R", CultureInfo.InvariantCulture)));
                uiTarget = previousUi; capturedPanel.targetTexture = previousUi;
                camera.targetTexture = previousCameraTarget; camera.aspect = previousAspect;
                camera.orthographicSize = previousSize; camera.transform.position = previousPosition;
                sceneTarget.Release(); overlayTarget.Release();
                UnityEngine.Object.DestroyImmediate(sceneTarget); UnityEngine.Object.DestroyImmediate(overlayTarget);
                UnityEngine.Object.DestroyImmediate(scenePixels); UnityEngine.Object.DestroyImmediate(uiPixels);
            }

            void Place(string id, string definition, int x) => Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, 1), 0, out var reason), Is.True, reason);
            bool Missing(string actor) => world.Bodies.TryReadPart(actor, slot, out var part) && part.Missing;
            void Click(string name)
            {
                var button = root.Q<Button>(name); Assert.That(button, Is.Not.Null, name);
                using var submit = NavigationSubmitEvent.GetPooled(); submit.target = button; button.SendEvent(submit);
            }
            void SelectPatient(string actor)
            {
                Click("colonist-" + actor); Click("inspect-tab-health");
                root.Q<Toggle>("medical-expanded").value = true;
                root.Q<DropdownField>("body-part").value = slot;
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
