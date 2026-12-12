using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureWaterSurface()
        {
            bool particleCapture=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LIVING_PARTICLES")=="1";
            bool lakeDetail=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LAKE_DETAIL")=="1";
            if(particleCapture)
                File.WriteAllLines(EvidencePath("ledge-contracts.txt"),
                    RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.WaterNavigationContractTests))
                    .Concat(RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.ExcavationContractTests))));
            const int width = 22, height = 16, waterY = 8, imageWidth = 1280, imageHeight = 720;
            const string actor = "물가 관찰 주민";
            var cells = new CellData[width * height];
            var water = new List<LiquidCellVolume>();
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                int ground = x >= 8 && x <= 13 ? 5 : x >= 5 && x <= 16 ? 7 : 8;
                bool solid = y <= ground, cavity = !solid && y <= waterY;
                cells[y * width + x] = new CellData(TerrainKind.Ground,
                    solid ? CellArea.Blocked : CellArea.Exterior,
                    isNaturalTerrain: solid);
                if (cavity) water.Add(new LiquidCellVolume(new CellCoord(x, y), "water", y == waterY ? 250 : 1000));
            }
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            Assert.That(catalog, Is.Not.Null);
            var world = catalog.CreateNewGame(width, height, new CellData(TerrainKind.Ground, CellArea.Exterior),
                builderProfiles: Array.Empty<BuilderProfileSO>(), seed: 61429, initialCells: cells,
                naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water"), water,
                    Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
            Assert.That(world.SurfacePrecipitation, Is.Not.Null, "Demo new game must retain its actual rain accumulation rules.");
            var dryStart = new CellCoord(3, waterY + 1);
            var dryEnd = new CellCoord(4, waterY + 1);
            var wetEnd = new CellCoord(7, waterY);
            Assert.That(world.Construction.Workforce.TryAdd(actor, dryStart, 8, bodyPlanId: "body:human",
                origin: new CharacterOriginProfile(42, Array.Empty<InitialProficiency>(), actor, "beastfolk")), Is.True);
            Assert.That(world.Residents.TryEnroll(actor), Is.True);
            Assert.That(world.TryGrantStartingEquipmentForSetup(actor, new[]
                { "equipment-item:clothing:underwear", "equipment-item:clothing:shirt" }), Is.True);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor, true, out string reason), Is.True, reason);
            Assert.That(world.Liquids.DepthAt(wetEnd), Is.EqualTo(.25f));
            long originalWater = world.Liquids.TotalUnits;

            var camera = host.WorldCamera;
            var oldTarget = camera.targetTexture; var oldUi = uiTarget;
            var oldPosition = camera.transform.position;
            float oldSize = camera.orthographicSize, oldAspect = camera.aspect;
            var scene = new RenderTexture(imageWidth, imageHeight, 24); scene.Create();
            var overlay = new RenderTexture(imageWidth, imageHeight, 24); overlay.Create();
            var pixels = new Texture2D(imageWidth, imageHeight, TextureFormat.RGBA32, false);
            var uiPixels = new Texture2D(imageWidth, imageHeight, TextureFormat.RGBA32, false);
            using var report = new StreamWriter(EvidencePath("water-surface.txt"));
            byte[] bitmap=null;
            if(particleCapture || lakeDetail)
            {
                bitmap=new byte[54+imageWidth*imageHeight*4];
                using var writer=new BinaryWriter(new MemoryStream(bitmap));
                writer.Write((ushort)0x4d42);writer.Write(bitmap.Length);writer.Write(0);writer.Write(54);
                writer.Write(40);writer.Write(imageWidth);writer.Write(imageHeight);writer.Write((ushort)1);writer.Write((ushort)32);
                writer.Write(0);writer.Write(imageWidth*imageHeight*4);writer.Write(0);writer.Write(0);writer.Write(0);writer.Write(0);
            }
            try
            {
                uiTarget = overlay; capturedPanel.targetTexture = overlay;
                camera.targetTexture = scene; camera.aspect = imageWidth / (float)imageHeight;
                camera.orthographicSize = particleCapture?2.5f:lakeDetail?4.5f:6;
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(particleCapture?6:lakeDetail?9:11, particleCapture?9:8.5f, -10));
                host.SetEnvironmentInputs(new EnvironmentStepInputs(20, 70));
                foreach (string stage in particleCapture?new[]{"day"}:new[] { "day", "night", "rain" })
                {
                    host.SetSimulationSpeed(0);
                    var data = GridWorldPersistence.Capture(world);
                    Assert.That(data.calendar.enabled, Is.True);
                    data.calendar.elapsedSeconds = stage == "night" ? 400 : 100;
                    data.weather = SavedWeatherProfile.Capture(new WeatherDefinition(73, 1440, 1440, 1440, 1,
                        stage == "rain" ? 1 : 0, 1, 1));
                    var compiledMotion=world.Navigation.LedgeMotion;
                    if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LEDGE_CURVE")=="1")
                        Assert.That(ReferenceEquals(compiledMotion,LedgeMotionDefinition.Default),Is.False,"Actual catalog must bind the authored SO curve.");
                    Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out var restored, out string failure), Is.True, failure);
                    Assert.That(restored.Navigation.LedgeMotion,Is.SameAs(compiledMotion),"Scene reload retains the immutable authored motion definition.");
                    world = restored; host.ReplaceWorld(world, host.Coordinates);
                    camera.targetTexture = scene;
                    for (int i = 0; i < 8; i++) yield return null;
                    Assert.That(world.Weather.Kind, Is.EqualTo(stage == "rain" ? WeatherKind.Rain : WeatherKind.Clear));
                    var waterView = FindMesh("Terrain water");
                    var contacts = FindMesh("Water contact ripples");
                    var waterMaterial = waterView.GetComponent<MeshRenderer>().sharedMaterial;
                    Assert.That(waterMaterial, Is.Not.Null);
                    Assert.That(Indices(waterView), Is.GreaterThan(0), "The actual lake must have water geometry.");
                    if(lakeDetail)
                    {
                        var backdrop=FindMesh("Distant subsurface");
                        Assert.That(Indices(backdrop),Is.GreaterThan(0),"Open lake depression has a real earth backdrop.");
                        Assert.That(backdrop.GetComponent<MeshRenderer>().sortingOrder,Is.LessThan(0),"Earth backdrop stays behind characters and terrain.");
                        Assert.That(waterMaterial.GetVector("_WaterMotion").x,Is.EqualTo(
                            AssetDatabase.LoadAssetAtPath<WorldSiteArtSO>("Assets/Settings/World/Demo/DemoSiteArt.asset").Water.WavePixels));
                        Assert.That(ShoreCap(),Is.Null,"Submerged natural bank must not retain a dry grass cap.");
                    }
                    Assert.That(world.Construction.Workforce.TryReadWorker(actor, out var initialWorker), Is.True);
                    Assert.That(initialWorker.Cell, Is.EqualTo(dryStart), "Each period continues from the previous real return order.");
                    long stageWater = world.Liquids.TotalUnits;
                    double gameBegan = world.Facilities.SimulatedSeconds;
                    float clockBefore = waterMaterial.GetFloat("_WaterClock");
                    host.SetSimulationSpeed(1);
                    // Normal simulation settles the published light field and starts real rain particles.
                    double settleUntil = Time.realtimeSinceStartupAsDouble + 1;
                    while (Time.realtimeSinceStartupAsDouble < settleUntil) yield return null;
                    if (stage != "rain") Assert.That(Indices(contacts), Is.Zero, "A stationary dry resident must not emit footsteps.");
                    Capture(EvidencePath("water-surface-" + stage + ".png"));
                    if (stage == "rain")
                    {
                        var rainPoints = new List<Vector4>(); contacts.sharedMesh.GetUVs(1, rainPoints);
                        Assert.That(Indices(contacts), Is.GreaterThan(0));
                        Assert.That(rainPoints.Any(p => p.x >= 5 && p.x < 8 || p.x >= 14 && p.x < 17), Is.True,
                            "Actual rain must hit shallow water instead of the unshifted logical ground plane.");
                        Assert.That(rainPoints.Any(p => p.x >= 8 && p.x < 14), Is.True, "Actual rain must also hit deep water.");
                    }
                    string folder = EvidencePath("water-surface-" + stage + "-frames"); Directory.CreateDirectory(folder);
                    using var trace = new StreamWriter(EvidencePath("water-surface-" + stage + "-trace.tsv"));
                    trace.WriteLine("frame\trealtime\twallSeconds\tgameSeconds\tphase\tx\ty\tnextX\tnextY\tdepth\twaterTotal\tweather\tintensity\tcalendarMinute\tcalendarLight\twaterClock\tcontactIndices\tfraction\tlift");
                    Issue(dryEnd);
                    int frame = 0, phase = 0, maxWetContactIndices = 0, maxStationaryRainIndices = 0;
                    var particlePools=particleCapture?host.GetComponentsInChildren<ParticleSystem>().Where(p=>p.transform.parent.name=="Living pixel particles").ToArray():Array.Empty<ParticleSystem>();
                    int peakSoil=0,peakSplash=0;
                    bool jumpedDown=false,jumpedUp=false;
                    bool wetArrived = false, returned = false;
                    double started = Time.realtimeSinceStartupAsDouble, nextFrame = started, stationaryAt = -1;
                    while (frame < 180 || !returned)
                    {
                        Assert.That(Time.realtimeSinceStartupAsDouble - started, Is.LessThan(120),
                            "Lake capture must finish real movement; phase=" + phase);
                        while (Time.realtimeSinceStartupAsDouble < nextFrame) yield return null;
                        Assert.That(world.Construction.Workforce.TryReadWorker(actor, out var worker), Is.True);
                        if(worker.TravelLift>0 && worker.NextCell.HasValue)
                        {
                            if(worker.NextCell.Value.Y<worker.Cell.Y)jumpedDown=true;
                            if(worker.NextCell.Value.Y>worker.Cell.Y)jumpedUp=true;
                        }
                        int contactIndices = Indices(contacts);
                        if(particleCapture)
                        {
                            int soilCount=particlePools.Single(p=>p.name=="Soil puffs").particleCount;
                            int splashCount=particlePools.Single(p=>p.name=="Foot splashes").particleCount;
                            if(soilCount>peakSoil)Capture(EvidencePath("soil-particle-peak.png"));
                            if(splashCount>peakSplash)Capture(EvidencePath("splash-particle-peak.png"));
                            peakSoil=Math.Max(peakSoil,soilCount);
                            peakSplash=Math.Max(peakSplash,splashCount);
                        }
                        if (phase == 1) maxWetContactIndices = Math.Max(maxWetContactIndices, contactIndices);
                        if (phase == 2 && stage == "rain") maxStationaryRainIndices = Math.Max(maxStationaryRainIndices, contactIndices);
                        if (phase == 0 && worker.Cell == dryEnd && Time.realtimeSinceStartupAsDouble - started >= 1)
                        {
                            if (stage != "rain") Assert.That(contactIndices, Is.Zero, "Actual dry-land movement must not create water ripples.");
                            Issue(wetEnd); phase = 1;
                        }
                        else if (phase == 1 && worker.Cell == wetEnd)
                        {
                            wetArrived = true; phase = 2; stationaryAt = Time.realtimeSinceStartupAsDouble;
                        }
                        else if (phase == 2 && Time.realtimeSinceStartupAsDouble - stationaryAt >= 2)
                        {
                            if (stage != "rain") Assert.That(contactIndices, Is.Zero, "Stationary shallow-water resident must stop producing footsteps after their lifetime.");
                            Issue(dryStart); phase = 3;
                        }
                        else if (phase == 3 && worker.Cell == dryStart) { returned = true; phase = 4; }
                        Capture(Path.Combine(folder, frame.ToString("D4") + ".png"));
                        double stamp = Time.realtimeSinceStartupAsDouble;
                        trace.WriteLine(FormattableString.Invariant($"{frame}\t{stamp:R}\t{stamp - started:R}\t{world.Facilities.SimulatedSeconds:R}\t{phase}\t{worker.Cell.X}\t{worker.Cell.Y}\t{worker.NextCell?.X}\t{worker.NextCell?.Y}\t{world.Liquids.DepthAt(worker.Cell):R}\t{world.Liquids.TotalUnits}\t{world.Weather.Kind}\t{world.Weather.Intensity:R}\t{world.Calendar.Minute}\t{world.Calendar.OutdoorLight:R}\t{waterMaterial.GetFloat("_WaterClock"):R}\t{contactIndices}\t{worker.TravelFraction:R}\t{worker.TravelLift:R}"));
                        frame++; nextFrame += particleCapture || lakeDetail?1.0/30:.05;
                        yield return null;
                    }
                    Assert.That(wetArrived && returned, Is.True, "Both actual shallow-water arrival and dry return must complete.");
                    Assert.That(maxWetContactIndices, Is.GreaterThan(0), "Actual shallow-water walking must produce contact ripple geometry.");
                    if (stage == "rain")
                        Assert.That(maxStationaryRainIndices, Is.GreaterThan(0), "Rain must continue producing water contacts while the resident stands still.");
                    else
                        Assert.That(world.Liquids.TotalUnits, Is.EqualTo(stageWater), "Presentation and footsteps must conserve the enclosed lake's water.");
                    Assert.That(waterMaterial.GetFloat("_WaterClock"), Is.GreaterThan(clockBefore), "Water surface clock must advance during actual play.");
                    host.SetSimulationSpeed(0);
                    if(particleCapture)
                    {
                        Assert.That(particlePools.Length,Is.EqualTo(5));
                        Assert.That(particlePools.All(p=>p.main.loop && !p.emission.enabled),Is.True,"Reusable pools remain available without automatic emission.");
                        Assert.That(host.GetComponentsInChildren<ParticleSystem>().Count(p=>p.transform.parent.name=="Living pixel particles"),Is.EqualTo(5),"Movement reuses pools.");
                        Assert.That(jumpedDown && jumpedUp,Is.True,"Actual actor must descend and ascend natural ledges without a stair link.");
                        Assert.That(peakSoil,Is.GreaterThanOrEqualTo(6),"Dry-bank landing emits its doubled burst.");
                        Assert.That(peakSplash,Is.GreaterThanOrEqualTo(8),"Shallow-water landing emits its doubled burst at the surface.");
                        var times=particlePools.Select(p=>p.time).ToArray();
                        for(int i=0;i<8;i++)yield return null;
                        CollectionAssert.AreEqual(times,particlePools.Select(p=>p.time).ToArray(),"Pause freezes particles.");
                        File.WriteAllText(EvidencePath("foot-particles.txt"),$"PASS actual move orders descend/ascend natural bank without stairs; jumpedDown={jumpedDown}, jumpedUp={jumpedUp}; landing soil peak={peakSoil}, splash peak={peakSplash}; pools=5 before/after; pause times unchanged; water conserved.\n");
                    }
                    for (int i = 0; i < 3; i++) yield return null;
                    float pausedClock = waterMaterial.GetFloat("_WaterClock");
                    var pausedContactVertices = contacts.sharedMesh.vertices;
                    for (int i = 0; i < 8; i++) yield return null;
                    Assert.That(waterMaterial.GetFloat("_WaterClock"), Is.EqualTo(pausedClock), "Paused water animation must remain frozen.");
                    CollectionAssert.AreEqual(pausedContactVertices, contacts.sharedMesh.vertices, "Paused contact geometry must remain frozen.");
                    report.WriteLine(FormattableString.Invariant($"PASS {stage}: frames={frame}, hostSpeed=1, manualTick=false, wallSeconds={Time.realtimeSinceStartupAsDouble - started:R}, gameSeconds={world.Facilities.SimulatedSeconds - gameBegan:R}, waterBefore={stageWater}, waterAfter={world.Liquids.TotalUnits}, initialWater={originalWater}, wetContactIndicesMax={maxWetContactIndices}, stationaryRainIndicesMax={maxStationaryRainIndices}, pauseClock={pausedClock:R}"));
                    report.Flush();
                }
                if(particleCapture)yield break;
                var roofs = new List<BoundaryEdit>();
                for (int x = 14; x <= 16; x++) roofs.Add(new BoundaryEdit(new BoundaryCoord(x, 10, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
                Assert.That(world.TryChangeBoundaries(roofs, out _, out var roofFailure), Is.True, roofFailure.ToString());
                host.SetSimulationSpeed(1);
                double coveredUntil = Time.realtimeSinceStartupAsDouble + 3;
                while (Time.realtimeSinceStartupAsDouble < coveredUntil) yield return null;
                var coveredContacts = FindMesh("Water contact ripples");
                var ripplePoints = new List<Vector4>(); coveredContacts.sharedMesh.GetUVs(1, ripplePoints);
                if (Indices(coveredContacts) > 0)
                    foreach (var point in ripplePoints) Assert.That(point.x < 14 || point.x >= 17, Is.True, "Roof-covered water must not receive rain impacts.");
                Capture(EvidencePath("water-surface-covered.png"));
                report.WriteLine("PASS actual roof over columns14..16 excludes rain contacts after existing ripples expire.");
                if(lakeDetail)
                {
                    host.SetSimulationSpeed(0);
                    var saved=GridWorldPersistence.Capture(world);
                    var template=world;
                    foreach(int filmUnits in new[]{0,1})
                    {
                        var input=filmUnits==0?Array.Empty<LiquidCellVolume>():new[]{new LiquidCellVolume(wetEnd, "water",filmUnits)};
                        var candidate=catalog.CreateNewGame(width,height,new CellData(TerrainKind.Ground,CellArea.Exterior),
                            builderProfiles:Array.Empty<BuilderProfileSO>(),seed:61429,initialCells:cells,
                            naturalEnvironment:new NaturalEnvironmentSetup(new LiquidDefinition("water"),input,
                                Array.Empty<ResourceSiteDefinition>(),Array.Empty<ResourceSitePlacement>()));
                        host.ReplaceWorld(candidate,host.Coordinates);camera.targetTexture=scene;
                        for(int i=0;i<4;i++)yield return null;
                        Assert.That(ShoreCap(),Is.Not.Null,"Dry ground and a sub-pixel water film retain the authored turf.");
                    }
                    Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,template,out var wetRestored,out string restoreFailure),Is.True,restoreFailure);
                    world=wetRestored;host.ReplaceWorld(world,host.Coordinates);camera.targetTexture=scene;
                    for(int i=0;i<4;i++)yield return null;
                    Assert.That(ShoreCap(),Is.Null,"Restored submerged bank hides dry turf.");
                    Assert.That(world.Liquids.TotalUnits,Is.EqualTo(template.Liquids.TotalUnits));
                    report.WriteLine("PASS controlled dry/1-unit-film worlds retain turf; original wet world JSON restore hides turf and preserves liquid quantity. These are valid setup/restore cases, not a gameplay pump test.");
                }
                report.WriteLine("Controlled DemoCatalog world: same12-cell outdoor lake and camera, shallow depth.25 and center2.25, natural bank without stairs, actual drafted move orders; calendar100/400seconds and deterministic full-day clear/rain weather profiles restored through the public scene-reload path. Rain retains its normal accumulation. No manual ticks, position changes, injected ripple events, or frame-state rewrites.");
                report.WriteLine("PNG frames target20fps; trace records actual capture stamps. Encode with observed intervals, preserving slower capture durations. Scene and UI rendered in the same frame and composited using actual UI alpha.");
            }
            finally
            {
                host.SetSimulationSpeed(0);
                camera.targetTexture = oldTarget; camera.aspect = oldAspect;
                camera.orthographicSize = oldSize; camera.transform.position = oldPosition;
                uiTarget = oldUi; capturedPanel.targetTexture = oldUi;
                scene.Release(); overlay.Release();
                UnityEngine.Object.Destroy(scene); UnityEngine.Object.Destroy(overlay);
                UnityEngine.Object.Destroy(pixels); UnityEngine.Object.Destroy(uiPixels);
            }

            void Issue(CellCoord destination)
            {
                Assert.That(world.CharacterOrderCommands.TryIssue(actor,
                    new OrderTarget("tactics", destination.X + ":" + destination.Y, "move"), out string rejected), Is.True, rejected);
            }
            UnityEngine.Tilemaps.TileBase ShoreCap()
            {
                var map=host.GetComponentsInChildren<UnityEngine.Tilemaps.Tilemap>().Single(m=>m.name=="Natural rock");
                return map.GetTile(new Vector3Int(wetEnd.X,(wetEnd.Y-1)*3+2,1));
            }
            MeshFilter FindMesh(string name)
            {
                var matches = host.GetComponentsInChildren<MeshFilter>(true).Where(f => f.name == name).ToArray();
                Assert.That(matches.Length, Is.EqualTo(1), "Actual production mesh " + name);
                return matches[0];
            }
            int Indices(MeshFilter filter) => !filter.GetComponent<MeshRenderer>().enabled || filter.sharedMesh == null ||
                filter.sharedMesh.subMeshCount == 0 ? 0 : filter.sharedMesh.GetSubMesh(0).indexCount;
            void Capture(string path)
            {
                camera.targetTexture = scene; camera.Render();
                ClearDemoUiTarget(); RenderOffscreenPanels();
                var previous = RenderTexture.active;
                try
                {
                    RenderTexture.active = scene; pixels.ReadPixels(new Rect(0, 0, imageWidth, imageHeight), 0, 0, false);
                    RenderTexture.active = overlay; uiPixels.ReadPixels(new Rect(0, 0, imageWidth, imageHeight), 0, 0, false);
                    var colors = pixels.GetRawTextureData<Color32>(); var ui = uiPixels.GetRawTextureData<Color32>();
                    for (int i = 0; i < colors.Length; i++)
                    {
                        var a = ui[i]; var b = colors[i]; int inv = 255 - a.a;
                        colors[i] = new Color32((byte)((a.r * a.a + b.r * inv) / 255), (byte)((a.g * a.a + b.g * inv) / 255),
                            (byte)((a.b * a.a + b.b * inv) / 255), 255);
                    }
                    if(bitmap!=null && Path.GetFileName(Path.GetDirectoryName(path)).EndsWith("-frames",StringComparison.Ordinal))
                    {
                        for(int i=0;i<colors.Length;i++)
                        {var c=colors[i];int at=54+i*4;bitmap[at]=c.b;bitmap[at+1]=c.g;bitmap[at+2]=c.r;bitmap[at+3]=255;}
                        File.WriteAllBytes(Path.ChangeExtension(path,".bmp"),bitmap);
                    }
                    else {pixels.Apply(false);File.WriteAllBytes(path,pixels.EncodeToPNG());}
                }
                finally { RenderTexture.active = previous; }
            }
        }
    }
}
