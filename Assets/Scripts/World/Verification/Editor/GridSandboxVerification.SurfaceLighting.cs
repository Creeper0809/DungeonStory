using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureSurfaceLighting()
        {
            bool wetCharacters = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CHARACTER_WETNESS") == "1";
            bool carriedArt = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CARRIED_ART") == "1";
            bool livingDetails = carriedArt || wetCharacters || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LIVING_DETAILS") == "1";
            int width = livingDetails ? 30 : 22, rightWall = livingDetails ? 26 : 18;
            const int height = 16, floorY = 9, imageWidth = 1280, imageHeight = 720;
            string metalActor = livingDetails ? "도윤" : "금속 조명 관찰 주민", clothActor = livingDetails ? "하린" : "천 조명 관찰 주민";
            var shirtSource = AssetDatabase.LoadAssetAtPath<Texture2D>(
                "Assets/Art/Characters/Aseprite/beastfolk/Items/male_adventure_top/male_legacy128/data.png");
            Assert.That(shirtSource, Is.Not.Null);
            Assert.That(shirtSource.width, Is.EqualTo(128)); Assert.That(shirtSource.height, Is.EqualTo(128));
            var shirtMetalMask = shirtSource.GetPixels32().Select(pixel => pixel.g == 2).ToArray();
            int authoredShirtMetalPixels = shirtMetalMask.Count(metal => metal);
            Assert.That(authoredShirtMetalPixels, Is.GreaterThan(0), "The authored shirt buckle must exercise the existing metal classification.");
            var cells = new CellData[width * height];
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
                cells[y * width + x] = new CellData(TerrainKind.Ground,
                    y < floorY ? CellArea.Blocked : x >= 8 && x < rightWall && y < 12 ? CellArea.Interior : CellArea.Exterior,
                    isNaturalTerrain: y < floorY);
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            var world = catalog.CreateWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Exterior), null,
                Array.Empty<BuilderProfileSO>(), cells, new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                    Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
            var boundaries = new List<BoundaryEdit>();
            for (int x = 8; x < rightWall; x++)
            {
                boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, 12, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
                boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, floorY, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
            }
            for (int y = floorY; y < 12; y++) foreach (int x in new[] { 8, rightWall })
                boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, y, BoundaryAxis.Vertical),
                    new CellBoundary(x == 8 && y == floorY ? BoundaryKind.OpenDoor : BoundaryKind.Wall)));
            Assert.That(world.TryChangeBoundaries(boundaries, out _, out var boundaryFailure), Is.True, boundaryFailure.ToString());
            Add(metalActor, 3, true); Add(clothActor, 7, false);
            Assert.That(world.Facilities.TryPlaceForSetup("surface-light-table", "demo-commons-table", new CellCoord(14, floorY), 0,
                out string placeFailure), Is.True, placeFailure);

            var camera = host.WorldCamera; var oldTarget = camera.targetTexture; var oldUi = uiTarget;
            var oldPosition = camera.transform.position; float oldSize = camera.orthographicSize, oldAspect = camera.aspect;
            var scene = new RenderTexture(imageWidth, imageHeight, 24, RenderTextureFormat.ARGBHalf); scene.Create();
            var display = new RenderTexture(imageWidth, imageHeight, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB); display.Create();
            var overlay = new RenderTexture(imageWidth, imageHeight, 24); overlay.Create();
            var pixels = new Texture2D(imageWidth, imageHeight, TextureFormat.RGBA32, false);
            var uiPixels = new Texture2D(imageWidth, imageHeight, TextureFormat.RGBA32, false);
            using var report = new StreamWriter(EvidencePath("surface-lighting.txt"));
            float observedTime = 0; Vector4 observedParams = default;
            float lampLight = 0;
            try
            {
                uiTarget = overlay; capturedPanel.targetTexture = overlay;
                camera.targetTexture = scene; camera.aspect = imageWidth / (float)imageHeight;
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SHADOW_READABILITY") == "1")
                {
                    var proof = CaptureShadowReadability(world, camera, pixels, path => Capture(path), metalActor, clothActor);
                    try { while (proof.MoveNext()) yield return proof.Current; }
                    finally { (proof as IDisposable)?.Dispose(); }
                    yield break;
                }
                if(carriedArt)
                {
                    var proof=CaptureCarriedGoods(world,camera,path=>Capture(path),metalActor);
                    try {while(proof.MoveNext())yield return proof.Current;}
                    finally{(proof as IDisposable)?.Dispose();}
                    yield break;
                }
                if(wetCharacters)
                {
                    var proof=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CLOTHING_LAYERS")=="1"
                        ? CaptureClothingLayers(world,camera,path=>Capture(path),clothActor)
                        : CaptureCharacterWetness(world,camera,path=>Capture(path),metalActor,clothActor);
                    try {while(proof.MoveNext()) yield return proof.Current;}
                    finally {(proof as IDisposable)?.Dispose();}
                    yield break;
                }
                if (livingDetails)
                {
                    var proof = CaptureLivingDetails(world,camera,path=>Capture(path),metalActor,clothActor);
                    try { while(proof.MoveNext()) yield return proof.Current; }
                    finally { (proof as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DOOR_ART") == "1")
                {
                    var doorArt = AssetDatabase.LoadAssetAtPath<WorldSiteArtSO>("Assets/Settings/World/Demo/DemoSiteArt.asset");
                    foreach (var pose in new[] { doorArt.Gate, doorArt.OpenGate })
                    {
                        Assert.That(pose, Is.Not.Null, "Door references must survive slice reimport.");
                        Assert.That(pose.rect.size, Is.EqualTo(new Vector2(128, 196)));
                        Assert.That(pose.pivot, Is.EqualTo(new Vector2(64, 0)));
                        Assert.That(pose.pixelsPerUnit, Is.EqualTo(64));
                    }
                    host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
                    camera.orthographicSize = 3.2f;
                    camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(8, 10.25f, -10));
                    var door = new BoundaryCoord(8, floorY, BoundaryAxis.Vertical);
                    foreach (bool open in new[] { false, true })
                    {
                        Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(door,
                            new CellBoundary(open ? BoundaryKind.OpenDoor : BoundaryKind.ClosedDoor)) }, out _, out var failure), Is.True, failure.ToString());
                        for (int i = 0; i < 6; i++) yield return null;
                        Capture(EvidencePath(open ? "door-open.png" : "door-closed.png"));
                    }
                    Assert.That(world.CharacterOrderCommands.TryIssue(clothActor,
                        new OrderTarget("tactics", "10:9", "move"), out string moveFailure), Is.True, moveFailure);
                    string frames = EvidencePath("door-frames"); Directory.CreateDirectory(frames);
                    host.SetSimulationSpeed(1);
                    double start = Time.realtimeSinceStartupAsDouble;
                    for (int frame = 0; frame < 100; frame++)
                    {
                        while (Time.realtimeSinceStartupAsDouble < start + frame * .05) yield return null;
                        Capture(Path.Combine(frames, frame.ToString("D4") + ".png"));
                    }
                    host.SetSimulationSpeed(0);
                    report.WriteLine("PASS door artwork: 128x196 canvas, 64 PPU, bottom-centre wall axis and original sprite references. Actual closed/open boundary render and 100 camera frames of an issued move through the open doorway. Runtime movement rules unchanged.");
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PERSONAL_CARE") == "1")
                {
                    var proof = CapturePersonalCare(world, camera, path => Capture(path), metalActor, clothActor);
                    try { while (proof.MoveNext()) yield return proof.Current; }
                    finally { (proof as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_STATE_DETAILS") == "1")
                {
                    var proof = CaptureStateDetails(world, camera, path => Capture(path), metalActor, clothActor);
                    try { while (proof.MoveNext()) yield return proof.Current; }
                    finally { (proof as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SOLAR_SHADOW") == "1")
                {
                    bool shaftDensity = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SHAFT_DENSITY") == "1";
                    bool soilContact = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SOIL_CONTACT") == "1";
                    var baseline = GridWorldPersistence.Capture(world);
                    foreach (int hour in soilContact ? new[] { 12 } : new[] { 8, 12, 16, 20 })
                    {
                        host.SetSimulationSpeed(0);
                        baseline.calendar.elapsedSeconds = ((hour - baseline.calendar.startHour + 24) % 24) * baseline.calendar.secondsPerDay / 24;
                        baseline.weather = SavedWeatherProfile.Capture(new WeatherDefinition(73, 1440, 1440, 1440, 1, 0, 1, 1));
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(baseline, world, out var next, out string failure), Is.True, failure);
                        world = next; host.ReplaceWorld(world, host.Coordinates); camera.targetTexture = scene;
                        camera.orthographicSize = 6.8f;
                        camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(10.5f, 11.3f, -10));
                        host.SetSimulationSpeed(1);
                        double settle = Time.realtimeSinceStartupAsDouble + .6;
                        while (Time.realtimeSinceStartupAsDouble < settle) yield return null;
                        host.SetSimulationSpeed(0);
                        for (int i = 0; i < 3; i++) yield return null;
                        Capture(EvidencePath("solar-" + hour + ".png"));
                        var direction = Shader.GetGlobalVector("_DungeonSkyDirection");
                        var projection = Shader.GetGlobalVector("_DungeonSkyProjection");
                        var shadowTexture = (Texture2D)Shader.GetGlobalTexture("_DungeonSkyHeights");
                        Assert.That(shadowTexture, Is.Not.Null);
                        bool leftShadow = Shadowed(7, floorY + .04f), rightShadow = Shadowed(19, floorY + .04f);
                        if (hour == 8) { Assert.That(direction.x, Is.GreaterThan(0)); Assert.That(leftShadow, Is.True); Assert.That(rightShadow, Is.False); }
                        if (hour == 12) { Assert.That(Math.Abs(direction.x), Is.LessThan(.03)); Assert.That(leftShadow, Is.False); Assert.That(rightShadow, Is.False); }
                        if (hour == 16) { Assert.That(direction.x, Is.LessThan(0)); Assert.That(leftShadow, Is.False); Assert.That(rightShadow, Is.True); }
                        Assert.That(Shadowed(10, 10), Is.True, "The real roof must block the sky inside the building.");
                        var atmosphere = host.GetComponentsInChildren<MeshRenderer>().First(r => r.name == "Sky shafts and dust");
                        Assert.That(atmosphere.sortingOrder, Is.LessThan(0), "Atmosphere belongs behind terrain.");
                        Assert.That(atmosphere.sharedMaterial.renderQueue, Is.EqualTo(3000), "Share the backdrop/terrain transparent queue so sorting order applies.");
                        Assert.That(atmosphere.sharedMaterial.GetVector("_AtmosphereSettings").z, Is.EqualTo(direction.z).Within(.00001f));
                        if (shaftDensity)
                        {
                            var shaftMesh = atmosphere.GetComponent<MeshFilter>().sharedMesh;
                            var vertices = shaftMesh.vertices;
                            var uv = new List<Vector3>(); shaftMesh.GetUVs(0,uv);
                            var visibleSeeds = new HashSet<float>();
                            for (int v = 0; v+3 < vertices.Length; v+=4)
                            {
                                if (uv[v].z >= .5f) continue;
                                Vector2 lo = new(float.PositiveInfinity,float.PositiveInfinity), hi = new(float.NegativeInfinity,float.NegativeInfinity);
                                for (int k=0;k<4;k++)
                                {
                                    Vector2 projected = camera.WorldToViewportPoint(atmosphere.transform.TransformPoint(vertices[v+k]));
                                    lo = Vector2.Min(lo,projected); hi = Vector2.Max(hi,projected);
                                }
                                if (lo.x < 1 && hi.x > 0 && lo.y < 1 && hi.y > 0) visibleSeeds.Add(uv[v].y);
                            }
                            float opacity = atmosphere.sharedMaterial.GetVector("_AtmosphereSettings").x;
                            Assert.That(visibleSeeds.Count, Is.GreaterThanOrEqualTo(4), "Several independent canopy openings must cover this full outdoor view.");
                            if (hour == 12) Assert.That(opacity, Is.GreaterThan(.08f), "Noon sunlight must retain its authored visible strength.");
                            report.WriteLine($"PASS shaft coverage hour={hour}: {visibleSeeds.Count} independent shaft meshes intersect camera, material opacity={opacity:R}; actual pixel appearance requires PNG review.");
                        }
                        for (int i = 0; i < 5; i++) yield return null;
                        Capture(EvidencePath("solar-" + hour + "-paused.png"));
                        Assert.That(Shader.GetGlobalVector("_DungeonSkyDirection"), Is.EqualTo(direction), "Paused calendar must freeze solar direction.");
                        report.WriteLine($"PASS solar hour={hour} actualMinute={world.Calendar.Minute} daylightHours={world.Calendar.DaylightHours} direction={direction} leftShadow={leftShadow} rightShadow={rightShadow} shaftsAgree=true paused=true");
                        report.Flush();
                        if (soilContact)
                        {
                            var art = AssetDatabase.LoadAssetAtPath<WorldSiteArtSO>("Assets/Settings/World/Demo/DemoSiteArt.asset");
                            var source = new Texture2D(2,2);
                            try
                            {
                                var firstSoil = art.SoilAt(0,0).sprite;
                                source.LoadImage(File.ReadAllBytes(AssetDatabase.GetAssetPath(firstSoil.texture)));
                                Assert.That(source.GetPixels32().All(p => p.a == 255), Is.True, "Soil must not contain transparent seams.");
                                for (int y=-3;y<=10;y++) for (int x=-3;x<=25;x++)
                                {
                                    var tile = art.SoilAt(x,y).sprite;
                                    Assert.That(tile.texture, Is.SameAs(firstSoil.texture));
                                    Assert.That(tile.rect.x, Is.EqualTo(((x%2+2)%2)*64));
                                    Assert.That(tile.rect.y, Is.EqualTo(((y%2+2)%2)*64));
                                    Assert.That(tile.texture.filterMode, Is.EqualTo(FilterMode.Point));
                                }
                            }
                            finally { UnityEngine.Object.DestroyImmediate(source); }
                            Capture(EvidencePath("soil-contact-off.png"), disableEarthContact: true);
                            var soilPosition = camera.transform.position; float soilSize = camera.orthographicSize;
                            camera.orthographicSize = 2.8f;
                            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(6, 8.5f, -10));
                            Capture(EvidencePath("soil-close.png"));
                            Capture(EvidencePath("soil-close-contact-off.png"), disableEarthContact: true);
                            camera.transform.position = soilPosition; camera.orthographicSize = soilSize;
                            report.WriteLine("PASS continuous soil sheet placement at negative/positive coordinates; source alpha fully opaque and point filtered. Actual full/close camera captures with contact on/off.");
                        }
                        if (hour == 12)
                        {
                            Capture(EvidencePath("solar-12-atmosphere-off.png"), disableAtmosphere: true);
                            var widePosition = camera.transform.position; float wideSize = camera.orthographicSize;
                            camera.orthographicSize = 2.8f;
                            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(5, 10.2f, -10));
                            Capture(EvidencePath("solar-12-materials.png"));
                            Capture(EvidencePath("solar-12-materials-atmosphere-off.png"), disableAtmosphere: true);
                            InspectSurfaceMaps("noon");
                            camera.orthographicSize = wideSize; camera.transform.position = widePosition;
                        }
                        if (!soilContact && hour == (shaftDensity ? 12 : 16))
                        {
                            string film = EvidencePath("solar-motion-frames"); Directory.CreateDirectory(film);
                            using var times = new StreamWriter(EvidencePath("solar-motion-trace.tsv"));
                            times.WriteLine("frame\trealtime\tcalendarMinute\tangleRadians");
                            float previousAngle = direction.z;
                            long previousMinute = world.Calendar.Minute;
                            int angleChanges = 0;
                            long startMinute = world.Calendar.Minute;
                            host.SetSimulationSpeed(4);
                            double began = Time.realtimeSinceStartupAsDouble;
                            for (int frame = 0; frame < 120; frame++)
                            {
                                while (Time.realtimeSinceStartupAsDouble < began + frame * .05) yield return null;
                                Capture(Path.Combine(film, frame.ToString("D4") + ".png"));
                                var rayDirection = Shader.GetGlobalVector("_DungeonSkyDirection");
                                if (world.Calendar.Minute > previousMinute)
                                {
                                    Assert.That(rayDirection.z, Is.GreaterThan(previousAngle), "Sun angle must keep advancing at every sampled minute.");
                                    angleChanges++;
                                    previousMinute = world.Calendar.Minute; previousAngle = rayDirection.z;
                                }
                                // Check an actual shaft edge, not only a uniform copied into the shader.
                                var shaftVertices = atmosphere.GetComponent<MeshFilter>().sharedMesh.vertices;
                                var shaftUv = new List<Vector3>(); atmosphere.GetComponent<MeshFilter>().sharedMesh.GetUVs(0, shaftUv);
                                bool sawShaft = false;
                                for (int vertex = 0; vertex + 3 < shaftVertices.Length; vertex += 4)
                                {
                                    if (shaftUv[vertex].z >= .5f) continue;
                                    var start = host.Coordinates.CellToWorld.inverse.MultiplyPoint3x4(atmosphere.transform.TransformPoint(shaftVertices[vertex]));
                                    var end = host.Coordinates.CellToWorld.inverse.MultiplyPoint3x4(atmosphere.transform.TransformPoint(shaftVertices[vertex+3]));
                                    var edge = ((Vector2)(end-start)).normalized;
                                    Assert.That(Vector2.Dot(edge,new Vector2(rayDirection.x,rayDirection.y)), Is.GreaterThan(.9999f));
                                    sawShaft = true; break;
                                }
                                Assert.That(sawShaft, Is.True, "Actual visible shaft geometry is required for the angle check.");
                                times.WriteLine(FormattableString.Invariant($"{frame}\t{Time.realtimeSinceStartupAsDouble:R}\t{world.Calendar.Minute}\t{rayDirection.z:R}"));
                                yield return null;
                            }
                            host.SetSimulationSpeed(0);
                            Assert.That(world.Calendar.Minute, Is.GreaterThan(startMinute));
                            Assert.That(Shader.GetGlobalVector("_DungeonSkyDirection").z, Is.GreaterThan(direction.z));
                            Assert.That(angleChanges, Is.GreaterThan(40));
                            if (!shaftDensity) Assert.That(previousAngle, Is.GreaterThan(3.0f), "Exercise the near-horizon interval beyond the former tangent clamp.");
                            report.WriteLine($"PASS per-minute angle changes={angleChanges}, actual shaft mesh agrees. Final angle radians={previousAngle:R}");
                            report.WriteLine($"PASS real4x film: {startMinute} to {world.Calendar.Minute}, no manual clock during film; 120 actual captures, timestamps in trace.");
                        }
                        if (hour == 8)
                        {
                            // A same-state diagnostic makes the previously missing cast shadow reviewable.
                            Capture(EvidencePath("solar-8-before.png"), disableSkyShadow: true);
                            var removals = boundaries.Where(b => b.Edge.Axis == BoundaryAxis.Vertical || b.Edge.Y == 12)
                                .Select(b => new BoundaryEdit(b.Edge, default)).ToArray();
                            Assert.That(world.TryChangeBoundaries(removals, out _, out var removeFailure), Is.True);
                            yield return null;
                            Capture(EvidencePath("solar-8-roof-removed.png"));
                            shadowTexture = (Texture2D)Shader.GetGlobalTexture("_DungeonSkyHeights");
                            Assert.That(Shadowed(7, floorY + .04f), Is.False, "Removing real blockers must refresh the projection while paused.");
                            report.WriteLine("PASS removed roof/walls: left shadow cleared while paused; later stages restore the same saved building.");
                        }
                        bool Shadowed(float x, float y)
                        {
                            int index = Mathf.FloorToInt((x * direction.y - y * direction.x - projection.x) * projection.y);
                            float hit = shadowTexture.GetPixel(index % shadowTexture.width, index / shadowTexture.width).r;
                            return hit > x*direction.x+y*direction.y + 2 / projection.y;
                        }
                    }
                    report.WriteLine("Controlled calendar restores, same layout/camera. PNGs show actual game rendering; no shadow pixels painted into images. Full Release/GC deferred to visual batch close.");
                    yield break;
                }
                foreach (string stage in new[] { "day", "night", "lamp", "lamp-off" })
                {
                    host.SetSimulationSpeed(0);
                    var saved = GridWorldPersistence.Capture(world);
                    Assert.That(saved.calendar.enabled, Is.True);
                    saved.calendar.elapsedSeconds = stage == "day" ? 100 : 400;
                    saved.weather = SavedWeatherProfile.Capture(new WeatherDefinition(73, 1440, 1440, 1440, 1, 0, 1, 1));
                    Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var next, out string failure), Is.True, failure);
                    world = next; host.ReplaceWorld(world, host.Coordinates); camera.targetTexture = scene;
                    host.SetEnvironmentInputs(new EnvironmentStepInputs(20, 70, stage == "lamp"
                        ? new[] { new EnvironmentSource(new CellCoord(13, 10), EnvironmentChannels.Light, 90, 5) }
                        : Array.Empty<EnvironmentSource>()));
                    bool indoors = stage == "lamp" || stage == "lamp-off";
                    camera.orthographicSize = indoors ? 2.6f : 2.8f;
                    camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(indoors ? 13.5f : 5, 10.2f, -10));
                    if (stage == "lamp")
                    {
                        Issue(clothActor, 12); Issue(metalActor, 10); host.SetSimulationSpeed(1);
                        double deadline = Time.realtimeSinceStartupAsDouble + 45;
                        while (!At(clothActor, 12) || !At(metalActor, 10))
                        { Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(deadline), "Real indoor approach orders must arrive."); yield return null; }
                    }
                    host.SetSimulationSpeed(1);
                    double settleUntil = Time.realtimeSinceStartupAsDouble + 2;
                    while (Time.realtimeSinceStartupAsDouble < settleUntil) yield return null;
                    Capture(EvidencePath("surface-lighting-" + stage + ".png"));
                    InspectSurfaceMaps(stage);
                    Assert.That(observedParams.y, Is.GreaterThan(0), "Authored warm rim strength must reach the actual world camera.");
                    Assert.That(observedParams.z, Is.GreaterThan(0), "Authored metal glint strength must reach the actual world camera.");
                    Assert.That(observedParams.w, Is.GreaterThan(0));
                    if (stage == "day") Assert.That(observedParams.x, Is.Zero, "Daytime must not receive moonlight rim.");
                    if (stage == "night") Assert.That(observedParams.x, Is.GreaterThan(0), "Actual outdoor night must enable moonlight rim.");
                    float field = ReadLight(new CellCoord(13, floorY));
                    if (stage == "lamp") lampLight = field;
                    if (stage == "lamp-off") Assert.That(field, Is.LessThan(lampLight), "Removing the public environment source must darken the published lamp field.");
                    string folder = EvidencePath("surface-lighting-" + stage + "-frames"); Directory.CreateDirectory(folder);
                    using var trace = new StreamWriter(EvidencePath("surface-lighting-" + stage + "-trace.tsv"));
                    trace.WriteLine("frame\trealtime\twallSeconds\tgameSeconds\tx\ty\ttravelFraction\tcalendarMinute\tcalendarLight\tlampField\tmoonStrength\tlampStrength\tmetalStrength\tinverseGlintSeconds\tsurfaceTime");
                    int destination = stage == "day" ? 5 : stage == "night" ? 3 : stage == "lamp" ? 16 : 10;
                    Issue(metalActor, destination);
                    double started = Time.realtimeSinceStartupAsDouble, due = started, gameStarted = world.Facilities.SimulatedSeconds;
                    float timeStarted = observedTime; int frame = 0; bool arrived = false;
                    while (frame < 120 || !arrived)
                    {
                        Assert.That(Time.realtimeSinceStartupAsDouble - started, Is.LessThan(90), "Actual lighting walk must finish: " + stage);
                        while (Time.realtimeSinceStartupAsDouble < due) yield return null;
                        Assert.That(world.Construction.Workforce.TryReadWorker(metalActor, out var worker), Is.True);
                        arrived |= worker.Cell == new CellCoord(destination, floorY);
                        Capture(Path.Combine(folder, frame.ToString("D4") + ".png"));
                        double stamp = Time.realtimeSinceStartupAsDouble;
                        trace.WriteLine(FormattableString.Invariant($"{frame}\t{stamp:R}\t{stamp - started:R}\t{world.Facilities.SimulatedSeconds:R}\t{worker.Cell.X}\t{worker.Cell.Y}\t{worker.TravelFraction:R}\t{world.Calendar.Minute}\t{world.Calendar.OutdoorLight:R}\t{ReadLight(new CellCoord(13, floorY)):R}\t{observedParams.x:R}\t{observedParams.y:R}\t{observedParams.z:R}\t{observedParams.w:R}\t{observedTime:R}"));
                        frame++; due = started + frame * .05; yield return null;
                    }
                    Assert.That(arrived, Is.True);
                    Assert.That(observedTime, Is.GreaterThan(timeStarted), "Surface animation must advance during normal host simulation.");
                    Assert.That(world.Facilities.SimulatedSeconds, Is.GreaterThan(gameStarted));
                    host.SetSimulationSpeed(0);
                    for (int i = 0; i < 3; i++) yield return null;
                    Capture(EvidencePath("surface-lighting-" + stage + "-paused.png")); float pausedTime = observedTime;
                    for (int i = 0; i < 8; i++) yield return null;
                    Capture(EvidencePath("surface-lighting-" + stage + "-paused-later.png"));
                    Assert.That(observedTime, Is.EqualTo(pausedTime), "Paused surface time must remain frozen across actual camera renders.");
                    Capture(EvidencePath("surface-lighting-" + stage + "-surface-off.png"), disableSurface: true);
                    if (stage == "day")
                    {
                        Capture(EvidencePath("daylight-after.png"));
                        Capture(EvidencePath("daylight-before.png"), beforeDayLook: true);
                        float closeSize = camera.orthographicSize; var closePosition = camera.transform.position;
                        camera.orthographicSize = 5.6f;
                        camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(9, 11.6f, -10));
                        for (int i = 0; i < 2; i++) yield return null;
                        Capture(EvidencePath("daylight-wide-after.png"));
                        Capture(EvidencePath("daylight-wide-before.png"), beforeDayLook: true);
                        if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TERRAIN_LIGHT_SEAMS") == "1")
                        {
                            var terrainMaterials = Resources.FindObjectsOfTypeAll<Material>()
                                .Where(m => m.HasProperty("_EarthSurface") &&
                                    (m.GetFloat("_EarthSurface") > .5f || m.GetFloat("_HorizontalSurface") > .5f)).ToArray();
                            Assert.That(terrainMaterials.Length, Is.GreaterThanOrEqualTo(2));
                            var earth = terrainMaterials.Select(m => m.GetFloat("_EarthSurface")).ToArray();
                            var horizontal = terrainMaterials.Select(m => m.GetFloat("_HorizontalSurface")).ToArray();
                            Capture(EvidencePath("terrain-after.png"));
                            try
                            {
                                foreach (var material in terrainMaterials)
                                { material.SetFloat("_EarthSurface", 0); material.SetFloat("_HorizontalSurface", 0); }
                                Capture(EvidencePath("terrain-before.png"));
                            }
                            finally
                            {
                                for (int i = 0; i < terrainMaterials.Length; i++)
                                { terrainMaterials[i].SetFloat("_EarthSurface", earth[i]); terrainMaterials[i].SetFloat("_HorizontalSurface", horizontal[i]); }
                            }
                            var heights = Shader.GetGlobalTexture("_DungeonTerrainSurface") as Texture2D;
                            Assert.That(heights, Is.Not.Null); Assert.That(heights.width, Is.EqualTo(width));
                            foreach (float surface in heights.GetPixelData<float>(0)) Assert.That(surface, Is.EqualTo(floorY));
                            report.WriteLine("Terrain seam A/B: same paused state and camera, only earth/horizontal surface material selection toggled. Actual terrain heights all match public fixture floorY.");
                        }
                        if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WALL_LIGHT_SEAM") == "1")
                        {
                            var wallMaterials = Resources.FindObjectsOfTypeAll<Material>()
                                .Where(m => m.HasProperty("_WallSurface") && m.GetFloat("_WallSurface") > .5f).ToArray();
                            Assert.That(wallMaterials.Length, Is.GreaterThan(0));
                            camera.orthographicSize = 1.1f;
                            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(8.4f, 11.5f, -10));
                            for (int i = 0; i < 2; i++) yield return null;
                            Capture(EvidencePath("wall-corner-after.png"));
                            try
                            {
                                foreach (var material in wallMaterials) material.SetFloat("_WallSurface", 0);
                                Capture(EvidencePath("wall-corner-before.png"));
                            }
                            finally { foreach (var material in wallMaterials) material.SetFloat("_WallSurface", 1); }
                            report.WriteLine("Wall seam A/B: same paused world/camera, only wall material sampling toggled. Room field, wallpaper and sprites unchanged.");
                        }
                        camera.orthographicSize = closeSize; camera.transform.position = closePosition;
                    }
                    report.WriteLine(FormattableString.Invariant($"PASS {stage}: frames={frame}, hostSpeed=1, manualTick=false, actualMoveArrived={arrived}, gameSeconds={world.Facilities.SimulatedSeconds - gameStarted:R}, wallSeconds={Time.realtimeSinceStartupAsDouble - started:R}, lampField={field:R}, pausedSurfaceTime={pausedTime:R}"));
                    report.Flush();
                }
                report.WriteLine("Controlled DemoCatalog world; public calendar restore100/400seconds, clear weather, actual equipped cuirass vs same-species body+shirt. The shirt includes an authored metal buckle; its visible atlas metal mask must exactly match source data.g==2 at every source coordinate, while armor adds metal beyond that mask. Warm source is an explicit light90 radius5 environment input, removed through SetEnvironmentInputs, not a fuel-lamp consumption test. Actual normal1x film has no shader override or appearance asset changes; the separate surface-off PNG is labelled below.");
                report.WriteLine("Original artwork uses Point-filtered RGBA and surface maps. GIF encoding must use actual trace intervals and retain slow captures; frames target20fps. Pixel brightness and artistic quality require visual review of PNG/GIF results.");
                report.WriteLine("The surface-off PNG is an explicitly labelled QA A/B: same paused world and camera, only _DungeonSurfaceParams zeroed during that camera render and immediately restored. Gameplay state/base world lighting are unchanged. Film has no override.");
            }
            finally
            {
                host.SetSimulationSpeed(0); camera.targetTexture = oldTarget; camera.aspect = oldAspect;
                camera.orthographicSize = oldSize; camera.transform.position = oldPosition;
                uiTarget = oldUi; capturedPanel.targetTexture = oldUi;
                scene.Release(); overlay.Release(); UnityEngine.Object.Destroy(scene); UnityEngine.Object.Destroy(overlay);
                display.Release(); UnityEngine.Object.Destroy(display);
                UnityEngine.Object.Destroy(pixels); UnityEngine.Object.Destroy(uiPixels);
            }

            void Add(string actor, int x, bool metal)
            {
                Assert.That(world.Construction.Workforce.TryAdd(actor, new CellCoord(x, floorY), livingDetails ? 16 : 8, bodyPlanId: "body:human",
                    origin: new CharacterOriginProfile(wetCharacters && !metal ? 1 : 42, Array.Empty<InitialProficiency>(), actor, "beastfolk")), Is.True);
                Assert.That(world.Residents.TryEnroll(actor), Is.True);
                // Living-detail captures need room for eight kg of water plus worn clothing.
                Assert.That(world.TryGrantStartingEquipmentForSetup(actor, wetCharacters && !metal
                    ? new[]{ "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }
                    : wetCharacters && metal
                    ? new[]{ "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes", "equipment-item:armor:cuirass" }
                    : livingDetails
                    ? new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }
                    : metal
                    ? new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt", "equipment-item:armor:cuirass" }
                    : new[] { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt" }), Is.True);
                Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor, true, out string reason), Is.True, reason);
                Assert.That(world.EquipmentQuery.ReadLoadout(actor).Any(i => i.Definition.Id == "gear:cuirass"), Is.EqualTo(metal && (!livingDetails || wetCharacters)));
            }
            void Issue(string actor, int x) => Assert.That(world.CharacterOrderCommands.TryIssue(actor,
                new OrderTarget("tactics", x + ":" + floorY, "move"), out string reason), Is.True, reason);
            bool At(string actor, int x) => world.Construction.Workforce.TryReadWorker(actor, out var worker) && worker.Cell == new CellCoord(x, floorY);
            float ReadLight(CellCoord cell)
            { Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.Light, cell, out float value), Is.True); return value; }
            void InspectSurfaceMaps(string stage)
            {
                int metalTiles = 0, exactShirtTiles = 0, additionalArmorTiles = 0, normalPixels = 0, interiorPixels = 0;
                var inspected = new HashSet<(Texture2D, int, int)>();
                foreach (var renderer in host.GetComponentsInChildren<MeshRenderer>())
                {
                    if (renderer.name != "Layered characters" || !renderer.enabled) continue;
                    var mesh = renderer.GetComponent<MeshFilter>().sharedMesh; var materials = renderer.sharedMaterials;
                    var uv = mesh.uv;
                    for (int sub = 0; sub < mesh.subMeshCount; sub++)
                    {
                        var material = materials[sub];
                        if (material.GetFloat("_HasSurfaceMap") < .5f) continue;
                        var rgba = material.mainTexture as Texture2D; var surface = material.GetTexture("_SurfaceMap") as Texture2D;
                        Assert.That(rgba, Is.Not.Null); Assert.That(surface, Is.Not.Null);
                        Assert.That(surface.width, Is.EqualTo(rgba.width)); Assert.That(surface.height, Is.EqualTo(rgba.height));
                        Assert.That(surface.filterMode, Is.EqualTo(FilterMode.Point)); Assert.That(rgba.filterMode, Is.EqualTo(FilterMode.Point));
                        var colors = rgba.GetPixels32(); var data = surface.GetPixels32(); var indices = mesh.GetIndices(sub);
                        for (int i = 0; i < indices.Length; i += 6)
                        {
                            Vector2 center = default; for (int j = 0; j < 6; j++) center += uv[indices[i + j]] / 6;
                            int left = Mathf.FloorToInt(center.x * rgba.width / 128) * 128;
                            int bottom = Mathf.FloorToInt(center.y * rgba.height / 128) * 128;
                            if (!inspected.Add((surface, left, bottom))) continue;
                            int metal = 0, ordinary = 0, additionalMetalPixels = 0;
                            bool shirtMaskExact = true;
                            for (int y = bottom; y < bottom + 128; y++) for (int x = left; x < left + 128; x++)
                            {
                                int index = y * rgba.width + x;
                                bool visibleMetal = colors[index].a >= 128 && data[index].b > 0;
                                bool authoredShirtMetal = shirtMetalMask[(y - bottom) * 128 + x - left];
                                shirtMaskExact &= visibleMetal == authoredShirtMetal;
                                if (visibleMetal && !authoredShirtMetal) additionalMetalPixels++;
                                if (colors[index].a < 128) continue;
                                Assert.That(data[index].a, Is.EqualTo(255));
                                if (data[index].b > 0) metal++; else ordinary++;
                                if (data[index].r != 128 || data[index].g != 128) normalPixels++;
                                if (x > left && x < left + 127 && y > bottom && y < bottom + 127 &&
                                    colors[index - 1].a == 255 && colors[index + 1].a == 255 &&
                                    colors[index - rgba.width].a == 255 && colors[index + rgba.width].a == 255)
                                {
                                    interiorPixels++;
                                    Assert.That(data[index].r, Is.EqualTo(128), "Fully surrounded composed pixels must not acquire a garment seam normal.");
                                    Assert.That(data[index].g, Is.EqualTo(128), "Fully surrounded composed pixels must not acquire a garment seam normal.");
                                }
                            }
                            Assert.That(metal + ordinary, Is.GreaterThan(0));
                            if (metal > 0) metalTiles++;
                            if (shirtMaskExact) exactShirtTiles++;
                            if (additionalMetalPixels > 0 && metal > authoredShirtMetalPixels) additionalArmorTiles++;
                            report.WriteLine($"surfaceMap {stage}: atlas={rgba.width}x{rgba.height} tile={left},{bottom} metalPixels={metal} nonMetalPixels={ordinary} authoredShirtMetalPixels={authoredShirtMetalPixels} shirtMaskExact={shirtMaskExact} additionalMetalPixels={additionalMetalPixels} point=true");
                        }
                    }
                }
                Assert.That(metalTiles, Is.GreaterThan(0), "Actual equipped metal must survive final composition into the surface atlas.");
                Assert.That(exactShirtTiles, Is.GreaterThan(0), "Actual body+shirt tile metal must exactly match the authored shirt data.g==2 mask; cloth and skin must not acquire metal classification.");
                Assert.That(additionalArmorTiles, Is.GreaterThan(0), "Actual equipped armor must add visible metal pixels beyond the authored shirt buckle mask.");
                Assert.That(normalPixels, Is.GreaterThan(0), "Actual composed silhouettes must contain outward edge normals.");
                Assert.That(interiorPixels, Is.GreaterThan(0), "The actual atlas must exercise fully surrounded composed pixels.");
                report.WriteLine($"surfaceMap {stage}: outwardNormalPixels={normalPixels} fullySurroundedNeutralPixels={interiorPixels}");
            }
            void Capture(string path, bool disableSurface = false, bool beforeDayLook = false, bool disableSkyShadow = false, bool disableAtmosphere = false, bool disableEarthContact = false)
            {
                bool observed = false;
                var atmosphereRenderer = disableAtmosphere ? host.GetComponentsInChildren<MeshRenderer>().First(r => r.name == "Sky shafts and dust") : null;
                Vector4 dayLook = default, sun = default, skyDirection = default, earthContact = default;
                var comparisonMaterials = beforeDayLook ? Resources.FindObjectsOfTypeAll<Material>()
                    .Where(m => m.shader && (m.shader.name == "DungeonStory/World/DungeonBackdrop" || m.shader.name == "DungeonStory/World/DungeonAtmosphere")).ToArray() : Array.Empty<Material>();
                var oldHaze = comparisonMaterials.Select(m => m.HasProperty("_Haze") ? m.GetVector("_Haze") : Vector4.zero).ToArray();
                foreach (var material in comparisonMaterials)
                {
                    if (material.HasProperty("_Haze")) material.SetVector("_Haze", new Vector4(0, 1, 0, 0));
                    if (material.HasProperty("_DstBlend")) material.SetFloat("_DstBlend", (float)BlendMode.OneMinusSrcAlpha);
                }
                void Observe(ScriptableRenderContext context, Camera rendered)
                {
                    if (rendered != camera) return;
                    if (atmosphereRenderer) atmosphereRenderer.enabled = false;
                    earthContact = Shader.GetGlobalVector("_DungeonEarthContact");
                    if (disableEarthContact) Shader.SetGlobalVector("_DungeonEarthContact", Vector4.zero);
                    skyDirection = Shader.GetGlobalVector("_DungeonSkyDirection");
                    if (disableSkyShadow) Shader.SetGlobalVector("_DungeonSkyDirection", new Vector4(skyDirection.x, skyDirection.y, skyDirection.z, 0));
                    observed = true; observedParams = Shader.GetGlobalVector("_DungeonSurfaceParams");
                    observedTime = Shader.GetGlobalFloat("_DungeonSurfaceTime");
                    dayLook = Shader.GetGlobalVector("_DungeonDayLook"); sun = Shader.GetGlobalVector("_DungeonSurfaceSun");
                    Assert.That(float.IsFinite(observedTime), Is.True);
                    for (int i = 0; i < 4; i++) Assert.That(float.IsFinite(observedParams[i]), Is.True);
                    Assert.That(Shader.GetGlobalFloat("_DungeonLightEnabled"), Is.EqualTo(1));
                    if (disableSurface) Shader.SetGlobalVector("_DungeonSurfaceParams", Vector4.zero);
                    if (beforeDayLook || disableSurface)
                    {
                        Shader.SetGlobalVector("_DungeonSurfaceSun", Vector4.zero);
                        Shader.SetGlobalVector("_DungeonDayLook", beforeDayLook ? Vector4.zero : new Vector4(dayLook.x, dayLook.y, dayLook.z, 0));
                    }
                }
                RenderPipelineManager.beginCameraRendering += Observe;
                try { camera.targetTexture = scene; camera.Render(); }
                finally
                {
                    RenderPipelineManager.beginCameraRendering -= Observe;
                    if (atmosphereRenderer) atmosphereRenderer.enabled = true;
                    Shader.SetGlobalVector("_DungeonEarthContact", earthContact);
                    Shader.SetGlobalVector("_DungeonSkyDirection", skyDirection);
                    if (disableSurface) Shader.SetGlobalVector("_DungeonSurfaceParams", observedParams);
                    Shader.SetGlobalVector("_DungeonDayLook", dayLook); Shader.SetGlobalVector("_DungeonSurfaceSun", sun);
                    for (int i = 0; i < comparisonMaterials.Length; i++)
                    {
                        var material = comparisonMaterials[i];
                        if (material.HasProperty("_Haze")) material.SetVector("_Haze", oldHaze[i]);
                        if (material.HasProperty("_DstBlend")) material.SetFloat("_DstBlend", (float)BlendMode.One);
                    }
                }
                Assert.That(observed, Is.True, "Actual world camera scope must publish surface globals.");
                ClearDemoUiTarget(); RenderOffscreenPanels(); var previous = RenderTexture.active;
                try
                {
                    // Match the game's SDR display transfer. Reading an HDR target directly into PNG
                    // stores linear values and incorrectly makes the entire world look darker.
                    bool previousWrite = GL.sRGBWrite;
                    try { GL.sRGBWrite = QualitySettings.activeColorSpace == ColorSpace.Linear; Graphics.Blit(scene, display); }
                    finally { GL.sRGBWrite = previousWrite; }
                    RenderTexture.active = display; pixels.ReadPixels(new Rect(0, 0, imageWidth, imageHeight), 0, 0, false);
                    RenderTexture.active = overlay; uiPixels.ReadPixels(new Rect(0, 0, imageWidth, imageHeight), 0, 0, false);
                    var colors = pixels.GetRawTextureData<Color32>(); var ui = uiPixels.GetRawTextureData<Color32>();
                    for (int i = 0; i < colors.Length; i++)
                    {
                        var a = ui[i]; var b = colors[i]; int inv = 255 - a.a;
                        colors[i] = new Color32((byte)((a.r * a.a + b.r * inv) / 255), (byte)((a.g * a.a + b.g * inv) / 255),
                            (byte)((a.b * a.a + b.b * inv) / 255), 255);
                    }
                    pixels.Apply(false); File.WriteAllBytes(path, pixels.EncodeToPNG());
                }
                finally { RenderTexture.active = previous; }
            }
        }
    }
}
