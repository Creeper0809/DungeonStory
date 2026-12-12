using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.ResourceSites;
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
        private static IEnumerator CaptureWorldLighting()
        {
            GridEnvironmentTests.ClosedDoorAttenuatesLightAndOpeningPublishesChange();
            const int baseY = 8, width = 24, height = 16, imageWidth = 1280, imageHeight = 720;
            const string actor = "조명 관찰 주민";
            var cells = new CellData[width * height];
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                cells[y * width + x] = new CellData(TerrainKind.Ground,
                    y <= baseY ? CellArea.Blocked : x >= 2 && x <= 20 && y < baseY + 4 ? CellArea.Interior : CellArea.Exterior, isNaturalTerrain: y <= baseY);
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var world = catalog.CreateWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Interior), null,
                Array.Empty<BuilderProfileSO>(), cells, new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                    Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
            var walls = new List<BoundaryEdit>();
            for (int x = 2; x <= 20; x++)
            {
                walls.Add(new BoundaryEdit(new BoundaryCoord(x, baseY + 4, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
                walls.Add(new BoundaryEdit(new BoundaryCoord(x, baseY + 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            }
            for (int y = baseY + 1; y < baseY + 4; y++) foreach (int x in new[] { 2, 21 })
                walls.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
            Assert.That(world.TryChangeBoundaries(walls, out _, out var error), Is.True, error.ToString());
            Place("lighting-bed", "medical-bed", 10); Place("lighting-table", "demo-commons-table", 5); Place("lighting-store", "demo-start-storage", 16);
            Assert.That(world.Construction.Workforce.TryAdd(actor, new CellCoord(22, baseY + 1), 8, bodyPlanId: "body:human",
                origin: new CharacterOriginProfile(42, Array.Empty<InitialProficiency>(), actor, "beastfolk")), Is.True);
            Assert.That(world.Residents.TryEnroll(actor), Is.True);
            Assert.That(world.TryGrantStartingEquipmentForSetup(actor, new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt" }), Is.True);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor, true, out var reason), Is.True, reason);
            var source = new[] { new EnvironmentSource(new CellCoord(12, baseY + 2), EnvironmentChannels.Light, 90, 5) };
            var air = new EnvironmentStepInputs(20, 80, source);
            var camera = host.WorldCamera; var oldTarget = camera.targetTexture; var oldUi = uiTarget;
            float oldAspect = camera.aspect, oldSize = camera.orthographicSize; var oldPosition = camera.transform.position;
            var scene = new RenderTexture(imageWidth, imageHeight, 24); scene.Create();
            var overlay = new RenderTexture(imageWidth, imageHeight, 24); overlay.Create();
            var pixels = new Texture2D(imageWidth, imageHeight, TextureFormat.RGBA32, false);
            var uiPixels = new Texture2D(imageWidth, imageHeight, TextureFormat.RGBA32, false);
            string folder = EvidencePath("lighting-frames"); Directory.CreateDirectory(folder);
            using var trace = new StreamWriter(EvidencePath("lighting-trace.tsv"));
            using var renderTrace = new StreamWriter(EvidencePath("lighting-render-scope.txt"));
            trace.WriteLine("frame\trealtime\tseconds\tstage\tcellX\tedgeLight\tlampLight\tcalendarLight");
            int frame = 0; double seconds = 0; string stage = "day-wall"; float wallLight = 0, closedLight = 0;
            try
            {
                SetTime(100); uiTarget = overlay; capturedPanel.targetTexture = overlay;
                camera.targetTexture = scene; camera.aspect = imageWidth / (float)imageHeight; camera.orthographicSize = 7;
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(13, baseY + 3, -10));
                for (int i = 0; i < 15; i++) yield return null;
                foreach (var kind in new[] { BoundaryKind.Wall, BoundaryKind.ClosedDoor, BoundaryKind.OpenDoor })
                {
                    stage = "day-" + kind; Door(kind);
                    for (int i = 0; i < 160; i++) { Tick(); yield return null; }
                    Capture(EvidencePath("lighting-" + stage + ".png"));
                    CheckAtmosphereRebuild(kind);
                    float value = Read(new CellCoord(20, baseY + 1));
                    if (kind == BoundaryKind.Wall) wallLight = value;
                    else if (kind == BoundaryKind.ClosedDoor) closedLight = value;
                    else Assert.That(value, Is.GreaterThan(closedLight), "Opening the actual door must admit more daylight.");
                }
                Assert.That(closedLight, Is.GreaterThan(wallLight), "Closed door transmission must differ from a solid wall.");
                SetTime(400); air = new EnvironmentStepInputs(20, 5, source); stage = "night-lamp";
                for (int i = 0; i < 160; i++) { Tick(); yield return null; }
                Capture(EvidencePath("lighting-night-lamp.png"));
                camera.orthographicSize = 3;
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(20, baseY + 2.5f, -10));
                foreach (int destination in new[] { 18, 22 })
                {
                    stage = "night-move-" + destination;
                    Assert.That(world.CharacterOrderCommands.TryIssue(actor, new OrderTarget("tactics", destination + ":" + (baseY + 1), "move"), out reason), Is.True, reason);
                    bool arrived = false;
                    for (int i = 0; i < 160; i++)
                    {
                        Tick(); yield return null; Capture(Path.Combine(folder, frame.ToString("D4") + ".png"));
                        Assert.That(world.Construction.Workforce.TryReadWorker(actor, out var worker), Is.True);
                        trace.WriteLine(FormattableString.Invariant($"{frame++}\t{Time.realtimeSinceStartupAsDouble:R}\t{seconds:R}\t{stage}\t{worker.Cell.X}\t{Read(new CellCoord(20, baseY + 1)):R}\t{Read(new CellCoord(12, baseY + 2)):R}\t{world.Calendar.OutdoorLight:R}"));
                        if (worker.Cell == new CellCoord(destination, baseY + 1)) { arrived = true; break; }
                    }
                    Assert.That(arrived, Is.True, "Real move order must arrive at " + destination);
                }
                float lit = Read(new CellCoord(12, baseY + 2)); air = new EnvironmentStepInputs(20, 5); stage = "night-lamp-off";
                camera.orthographicSize = 7;
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(13, baseY + 3, -10));
                for (int i = 0; i < 160; i++) { Tick(); yield return null; }
                Assert.That(Read(new CellCoord(12, baseY + 2)), Is.LessThan(lit), "Removing the input must darken the published field.");
                Capture(EvidencePath("lighting-night-lamp-off.png"));
                foreach (var time in new[] { (name: "day", elapsed: 100d), (name: "night", elapsed: 400d) })
                {
                    SetTime(time.elapsed);
                    air = new EnvironmentStepInputs(20, time.name == "day" ? 80 : 5);
                    host.SetEnvironmentInputs(air);
                    Assert.That(host.EnvironmentInputs.SourceCount, Is.Zero, "Atmosphere film must not inherit the earlier controlled lamp input.");
                    host.SetSimulationSpeed(1);
                    camera.orthographicSize = 3;
                    camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(20, baseY + 2.5f, -10));
                    string film = EvidencePath("atmosphere-" + time.name + "-frames"); Directory.CreateDirectory(film);
                    using var filmTrace = new StreamWriter(EvidencePath("atmosphere-" + time.name + "-trace.tsv"));
                    filmTrace.WriteLine("frame\trealtime\twallSeconds\tcalendarMinute\tcalendarLight\tdoorLight");
                    Door(BoundaryKind.ClosedDoor);
                    // Calendar restore rebuilds the derived field from initial70/20. Let normal1x updates settle before the first period screenshot.
                    for (double until = Time.realtimeSinceStartupAsDouble + 10; Time.realtimeSinceStartupAsDouble < until;) yield return null;
                    stage = "atmosphere-" + time.name + "-closed";
                    Capture(EvidencePath("atmosphere-" + time.name + "-closed.png"));
                    Door(BoundaryKind.OpenDoor);
                    for (double until = Time.realtimeSinceStartupAsDouble + 2; Time.realtimeSinceStartupAsDouble < until;) yield return null;
                    stage = "atmosphere-" + time.name + "-open";
                    Capture(EvidencePath("atmosphere-" + time.name + "-open.png"));
                    camera.orthographicSize = 7;
                    camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(13, baseY + 3, -10));
                    Capture(EvidencePath("atmosphere-" + time.name + "-wide.png"));
                    camera.orthographicSize = 3;
                    camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(20, baseY + 2.5f, -10));
                    double began = Time.realtimeSinceStartupAsDouble;
                    double gameBegan = GridWorldPersistence.Capture(world).calendar.elapsedSeconds;
                    for (int i = 0; i < 120; i++)
                    {
                        double due = began + i * .05;
                        while (Time.realtimeSinceStartupAsDouble < due) yield return null;
                        Capture(Path.Combine(film, i.ToString("D4") + ".png"));
                        double stamp = Time.realtimeSinceStartupAsDouble;
                        filmTrace.WriteLine(FormattableString.Invariant($"{i}\t{stamp:R}\t{stamp - began:R}\t{world.Calendar.Minute}\t{world.Calendar.OutdoorLight:R}\t{Read(new CellCoord(20, baseY + 1)):R}"));
                        yield return null;
                    }
                    host.SetSimulationSpeed(0);
                    double gameElapsed = GridWorldPersistence.Capture(world).calendar.elapsedSeconds - gameBegan;
                    Assert.That(gameElapsed, Is.GreaterThan(0), "Normal host simulation must advance during the atmosphere film.");
                    Assert.That(host.EnvironmentInputs.SourceCount, Is.Zero);
                    File.WriteAllText(EvidencePath("atmosphere-" + time.name + "-timing.txt"), FormattableString.Invariant($"hostSpeed=1\nmanualTick=false\ngameElapsed={gameElapsed:R}\nwallElapsed={Time.realtimeSinceStartupAsDouble - began:R}\nframes=120\ntargetInterval=.05\nEncode using actual trace timestamps; preserve slow captures rather than forcing20fps.\n"));
                }
                File.WriteAllText(EvidencePath("world-atmosphere.txt"), "Actual camera captures: day/night each120 consecutive frames at target20fps. Actual timestamps and game/wall elapsed are recorded; encode with observed intervals if capture is slower.\nControlled calendar restore100/400seconds, normal host simulation speed1, no manual Tick during atmosphere stage. Explicit source-free host environment inputs replace prior lamp inputs. Display animation follows normal runtime time.\nRight doorway(21,9) opens by public boundary command; upper right wall y10/11 and roof y12 remain solid. Close camera center20,10.5,size3 shows doorway and short diagonal light path to floor. Closed/open PNGs use identical camera geometry within each period.\n");
                File.WriteAllText(EvidencePath("world-lighting.txt"), "PASS actual boundary commands Wall/ClosedDoor/OpenDoor, real resident outside-inside-outside move, source removal.\nControlled calendar restore 100/400 seconds and explicit light90 radius5 input, not a placed fuel lamp. Calendar overrides outdoor air80/5; trace records actual calendar light.\nFrames advance .05 game seconds; encode20fps; realtime timestamps retained. Camera scene then UI composited in the same capture. No resident activity event added for display.\n");
            }
            finally
            {
                host.SetSimulationSpeed(0);
                camera.targetTexture = oldTarget; camera.aspect = oldAspect; camera.orthographicSize = oldSize; camera.transform.position = oldPosition;
                uiTarget = oldUi; capturedPanel.targetTexture = oldUi;
                scene.Release(); overlay.Release(); UnityEngine.Object.DestroyImmediate(scene); UnityEngine.Object.DestroyImmediate(overlay);
                UnityEngine.Object.DestroyImmediate(pixels); UnityEngine.Object.DestroyImmediate(uiPixels);
            }
            void Place(string id, string definition, int x) => Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, baseY + 1), 0, out var failure), Is.True, failure);
            void Door(BoundaryKind kind) => Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(new BoundaryCoord(21, baseY + 1, BoundaryAxis.Vertical), new CellBoundary(kind)) }, out _, out var failure), Is.True, failure.ToString());
            void Tick() { world.Tick(.05, air); seconds += .05; }
            void CheckAtmosphereRebuild(BoundaryKind kind)
            {
                MeshFilter filter = null;
                foreach (var candidate in host.GetComponentsInChildren<MeshFilter>(true))
                    if (candidate.name == "Sky shafts and dust")
                    {
                        Assert.That(filter, Is.Null, "The actual world must have one atmosphere batch.");
                        filter = candidate;
                    }
                Assert.That(filter, Is.Not.Null);
                var beforeMesh = filter.sharedMesh;
                var beforeVertices = beforeMesh.vertices; var beforeTriangles = beforeMesh.triangles;
                var beforeUv = new List<Vector3>(); beforeMesh.GetUVs(0, beforeUv);
                var originalPosition = camera.transform.position;
                var originalTransform = filter.transform.localToWorldMatrix;
                try
                {
                    // A real two-cell camera pan changes integer view bounds and clears the bounded ray cache.
                    camera.transform.position += host.Coordinates.CellToWorld.MultiplyVector(new Vector3(2, 0, 0));
                    Capture(EvidencePath("lighting-ray-cache-" + kind + "-pan.png"));
                    camera.transform.position = originalPosition;
                    Capture(EvidencePath("lighting-ray-cache-" + kind + "-restored.png"));
                    Assert.That(host.World, Is.SameAs(world));
                    Assert.That(host.WorldCamera, Is.SameAs(camera));
                    Assert.That(filter.transform.localToWorldMatrix, Is.EqualTo(originalTransform));
                    CollectionAssert.AreEqual(beforeVertices, filter.sharedMesh.vertices, "Incremental ray cache vertices must match a fresh rebuild at the identical camera.");
                    CollectionAssert.AreEqual(beforeTriangles, filter.sharedMesh.triangles, "Fresh rebuild must preserve all actual triangles.");
                    var afterUv = new List<Vector3>(); filter.sharedMesh.GetUVs(0, afterUv);
                    CollectionAssert.AreEqual(beforeUv, afterUv, "Fresh rebuild must preserve shaft/dust coordinates and kinds.");
                    renderTrace.WriteLine("PASS incremental/fresh atmosphere geometry " + kind + " vertices=" + beforeVertices.Length);
                    renderTrace.Flush();
                }
                finally { camera.transform.position = originalPosition; }
            }
            float Read(CellCoord cell) { Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.Light, cell, out float value), Is.True); return value; }
            void SetTime(double elapsed)
            {
                var data = GridWorldPersistence.Capture(world); Assert.That(data.calendar.enabled, Is.True);
                data.calendar.elapsedSeconds = elapsed;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out var next, out var failure), Is.True, failure);
                world = next; host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
            }
            void Capture(string path)
            {
                bool observed = false; float enabled = -1; int atmosphereVertices = -1;
                void Observe(ScriptableRenderContext context, Camera rendered)
                {
                    if (rendered != camera) return;
                    observed = true; enabled = Shader.GetGlobalFloat("_DungeonLightEnabled");
                    renderTrace.WriteLine($"{stage} file={Path.GetFileName(path)} frame={Time.frameCount} scope={enabled} hostEnabled={host.isActiveAndEnabled} hostCameraMatch={host.WorldCamera == rendered} cameraEnabled={rendered.enabled} hostWorldMatch={ReferenceEquals(host.World, world)} target={rendered.targetTexture?.name}");
                    var definition = new SerializedObject(host).FindProperty("definition").objectReferenceValue;
                    renderTrace.WriteLine("definition=" + AssetDatabase.GetAssetPath(definition));
                    if (definition != null)
                    {
                        var appearance = new SerializedObject(definition).FindProperty("appearance");
                        renderTrace.WriteLine("appearance=" + (appearance == null ? "field-missing" : AssetDatabase.GetAssetPath(appearance.objectReferenceValue)));
                    }
                    foreach (var view in host.GetComponentsInChildren<MeshRenderer>(true))
                        if (view.name == "Sky shafts and dust")
                        {
                            var filter = view.GetComponent<MeshFilter>(); var mat = view.sharedMaterial;
                            atmosphereVertices = filter.sharedMesh == null ? 0 : filter.sharedMesh.vertexCount;
                            renderTrace.WriteLine($"atmosphere active={view.gameObject.activeInHierarchy} renderer={view.enabled} vertices={filter.sharedMesh?.vertexCount} bounds={view.bounds} shader={mat?.shader.name} settings={mat?.GetVector("_AtmosphereSettings")} time={mat?.GetFloat("_AtmosphereTime")}");
                            if (!path.Contains("-frames"))
                            {
                                var points = filter.sharedMesh.vertices; var kinds = new List<Vector3>(); filter.sharedMesh.GetUVs(0, kinds);
                                var min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
                                var max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
                                int shafts = 0, dust = 0;
                                for (int i = 0; i < points.Length; i++)
                                {
                                    min = Vector3.Min(min, points[i]); max = Vector3.Max(max, points[i]);
                                    if (kinds[i].z > .5f) dust++; else shafts++;
                                    if (kinds[i].z > .5f ? dust <= 3 : shafts <= 3) renderTrace.WriteLine($"vertex[{i}] local={points[i]:R} world={view.transform.TransformPoint(points[i]):R} uv={kinds[i]:R}");
                                }
                                renderTrace.WriteLine($"mesh localMin={min:R} localMax={max:R} shaftVertices={shafts} dustVertices={dust}");
                            }
                        }
                    if (!path.Contains("-frames") && Shader.GetGlobalTexture("_DungeonLightField") is Texture2D field)
                    {
                        var fieldPixels = field.GetPixels32(); int valid = 0, exterior = 0, litPixels = 0;
                        foreach (var pixel in fieldPixels) { if (pixel.a > 127) valid++; if (pixel.g < 127) exterior++; if (pixel.r > 0) litPixels++; }
                        renderTrace.WriteLine($"field size={field.width}x{field.height} validAlpha={valid} exteriorG={exterior} positiveR={litPixels}");
                        for (int x = 0; x < world.Grid.Width; x++)
                        {
                            int y = world.Grid.Height - 1; var cell = new CellCoord(x, y);
                            world.Grid.TryGetCell(cell, out var data);
                            bool sampled = world.Environment.Query.TryGetValue(EnvironmentChannels.Light, cell, out float level);
                            var pixel = fieldPixels[y * field.width + x];
                            renderTrace.WriteLine($"gridTop {x},{y} area={data.Area} sampled={sampled} value={level:R} rgba={pixel.r},{pixel.g},{pixel.b},{pixel.a}");
                        }
                    }
                    renderTrace.Flush();
                }
                RenderPipelineManager.beginCameraRendering += Observe;
                try { camera.targetTexture = scene; camera.Render(); }
                finally { RenderPipelineManager.beginCameraRendering -= Observe; }
                Assert.That(Shader.GetGlobalFloat("_DungeonLightEnabled"), Is.Zero, "World camera must release lighting before same-frame UI rendering.");
                ClearDemoUiTarget(); RenderOffscreenPanels();
                Assert.That(Shader.GetGlobalFloat("_DungeonLightEnabled"), Is.Zero, "UI rendering must not retain the world light scope.");
                var previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = scene; pixels.ReadPixels(new Rect(0, 0, imageWidth, imageHeight), 0, 0, false);
                    RenderTexture.active = overlay; uiPixels.ReadPixels(new Rect(0, 0, imageWidth, imageHeight), 0, 0, false);
                    var colors = pixels.GetRawTextureData<Color32>(); var ui = uiPixels.GetRawTextureData<Color32>();
                    for (int i = 0; i < colors.Length; i++)
                    {
                        var a = ui[i]; var b = colors[i]; int inv = 255 - a.a;
                        colors[i] = new Color32((byte)((a.r * a.a + b.r * inv) / 255), (byte)((a.g * a.a + b.g * inv) / 255), (byte)((a.b * a.a + b.b * inv) / 255), 255);
                    }
                    pixels.Apply(false); File.WriteAllBytes(path, pixels.EncodeToPNG());
                }
                finally { RenderTexture.active = previous; }
                Assert.That(observed, Is.True, "Actual world camera begin scope must be observed.");
                Assert.That(enabled, Is.EqualTo(1), "Actual world camera render must enable the published dungeon light field; see lighting-render-scope.txt and captured PNG.");
                if (Path.GetFileName(path).StartsWith("atmosphere-") && Path.GetFileName(path).EndsWith("-open.png"))
                    Assert.That(atmosphereVertices, Is.GreaterThan(0), "Open doorway camera must contain actual atmosphere geometry; world mapping and valid-field mask gate the same production shader. See mesh and grid-top snapshots.");
            }
        }
    }
}
