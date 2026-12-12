using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Exploration;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureDarknessCoverage(Camera camera,Action<string> capture)
        {
            var world=host.World;
            var hud=host.GetComponent<UnityEngine.UIElements.UIDocument>().rootVisualElement;
            hud.style.display=UnityEngine.UIElements.DisplayStyle.None;
            host.SetSimulationSpeed(1);
            double until=Time.realtimeSinceStartupAsDouble+3;
            while(Time.realtimeSinceStartupAsDouble<until)yield return null;
            host.SetSimulationSpeed(0);
            var report=new List<string>();
            int dark=0,lit=0;float maxLight=0;
            for(int y=0;y<world.Grid.Height;y++)for(int x=0;x<world.Grid.Width;x++)
            {
                var cell=new CellCoord(x,y);
                if(!world.Grid.TryGetCell(cell,out var data)||data.Area!=CellArea.Interior)continue;
                world.Environment.Query.TryGetValue("light",cell,out float light);
                if(light>maxLight)maxLight=light;
                if(world.Exploration.Read(cell)==CellKnowledge.Visible)lit++;else dark++;
            }
            report.Add($"Interior visible={lit}, hidden={dark}, maximum light={maxLight}; masks follow actual illumination.");
            foreach(var frame in new[]{("whole",64f,18f,48f),("left",0f,22f,18f),("right",128f,22f,18f),("cliff",127f,27f,5f),("outside",152f,22f,12f),("deep",64f,-12f,24f)})
            {
                camera.orthographicSize=frame.Item4;
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(frame.Item2,frame.Item3,-10));
                for(int i=0;i<5;i++)yield return null;
                string imagePath=EvidencePath("darkness-"+frame.Item1+".png");
                capture(imagePath);
                if(frame.Item1=="cliff")
                {
                    var leaves=UnityEngine.Object.FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None)
                        .Where(r=>r.name=="Seeded backdrop tree crown" && r.enabled).ToArray();
                    foreach(var leaf in leaves)
                        report.Add($"Crown {leaf.sprite?.name} position={leaf.transform.position} bounds={leaf.bounds} color={leaf.color} texture={leaf.sprite?.texture.name} shader={leaf.sharedMaterial.shader.name}");
                    File.WriteAllLines(EvidencePath("crown-diagnostic.txt"),report);
                }
                if(frame.Item1=="whole" || frame.Item1=="deep")
                {
                    var pixels=new Texture2D(2,2,TextureFormat.RGBA32,false);
                    try
                    {
                        pixels.LoadImage(File.ReadAllBytes(imagePath));
                        var colors=pixels.GetPixels32();
                        int rows=frame.Item1=="deep"?pixels.height:200,leaks=0;
                        for(int i=0;i<rows*pixels.width;i++)if(colors[i].r>2||colors[i].g>2||colors[i].b>2)leaks++;
                        Assert.That(leaks,Is.Zero,"Underground background/VFX leak in "+frame.Item1);
                        report.Add($"PASS {frame.Item1}: {rows*pixels.width} deep-earth pixels opaque black.");
                    }
                    finally{UnityEngine.Object.DestroyImmediate(pixels);}
                }
                report.Add("Captured actual demo "+frame.Item1+" with exploration mask enabled.");
            }
            VerifyExplorationGpuMask();
            VerifyUnifiedSurfaceField(report);
            File.WriteAllLines(EvidencePath("darkness-coverage.txt"),report);
            hud.style.display=UnityEngine.UIElements.DisplayStyle.Flex;
        }

        // Probe the production HLSL on the GPU. Identical terrain translated across the
        // playable-map boundary must have the same visibility, including zero daylight.
        private static void VerifyUnifiedSurfaceField(List<string> report)
        {
            const string code=@"Shader ""Hidden/DungeonStory/SurfaceVisibilityProbe"" {
                SubShader { Pass { Cull Off ZWrite Off ZTest Always
                HLSLPROGRAM
                #pragma target 3.5
                #pragma vertex vert
                #pragma fragment frag
                #include ""Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl""
                #include ""Assets/Scripts/World/Presentation/Resources/LocalExploration.hlsl""
                float4 _Probe;
                struct I { float4 vertex:POSITION; float2 uv:TEXCOORD0; };
                struct O { float4 vertex:SV_POSITION; float2 uv:TEXCOORD0; };
                O vert(I v) { O o; o.vertex=TransformObjectToHClip(v.vertex.xyz);o.uv=v.uv;return o; }
                half4 frag(O v):SV_Target { half3 incident;float a=DungeonSurfaceVisibility(lerp(_Probe.xy,_Probe.zw,v.uv),incident);return half4(a,a,a,1); }
                ENDHLSL
                } } }";
            var shader=UnityEditor.ShaderUtil.CreateShaderAsset(code,false);
            var material=new Material(shader);
            var field=new Texture2D(8,8,TextureFormat.RGBAFloat,false,true){filterMode=FilterMode.Point};
            var knowledge=new Texture2D(8,8,TextureFormat.RGBAFloat,false,true){filterMode=FilterMode.Point};
            var heights=new Texture2D(48,1,TextureFormat.RGBAFloat,false,true){filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp};
            var target=new RenderTexture(192,64,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);target.Create();
            var pixels=new Texture2D(192,64,TextureFormat.RGBA32,false,true);
            var active=RenderTexture.active;
            string[] textureNames={"_DungeonLightField","_DungeonLocalKnowledge","_DungeonVisibilityHeights"};
            string[] vectorNames={"_DungeonLocalKnowledgeSize","_DungeonVisibilityLandscape","_DungeonVisibilityOutside","_DungeonVisibilityStyle"};
            var previousTextures=textureNames.Select(Shader.GetGlobalTexture).ToArray();
            var previousVectors=vectorNames.Select(Shader.GetGlobalVector).ToArray();
            float enabled=Shader.GetGlobalFloat("_DungeonLocalKnowledgeEnabled");
            try
            {
                Shader.SetGlobalFloat("_DungeonLocalKnowledgeEnabled",1);
                Shader.SetGlobalTexture(textureNames[0],field);Shader.SetGlobalTexture(textureNames[1],knowledge);Shader.SetGlobalTexture(textureNames[2],heights);
                Shader.SetGlobalVector(vectorNames[0],new Vector4(8,8,.125f,.125f));
                Shader.SetGlobalVector(vectorNames[1],new Vector4(-16,1f/48,0,1));
                Shader.SetGlobalVector(vectorNames[3],new Vector4(32,32,.7f,.2f));
                // Land at native texel centres. Exact grid-line samples are ambiguous
                // under interpolator rounding, especially across negative coordinates.
                const float texelCenter=1f/64;
                material.SetVector("_Probe",new Vector4(-8+texelCenter,texelCenter,16+texelCenter,8+texelCenter));
                var profiles=new[]{new[]{3,3,3,3,3,3,3,3},new[]{2,2,4,4,3,3,5,5},new[]{5,5,3,3,4,4,2,2}};
                int cases=0;
                foreach(var profile in profiles)foreach(float light in new[]{1f,0f})
                {
                    SetField(profile,light,false);var colors=Draw();
                    for(int y=0;y<64;y++)for(int x=0;x<64;x++)
                    {
                        int at=y*192+x;
                        Assert.That(Math.Abs(colors[at].r-colors[at+64].r),Is.LessThanOrEqualTo(1),$"Left/inside surface mismatch {cases}: {x},{y}");
                        Assert.That(Math.Abs(colors[at+128].r-colors[at+64].r),Is.LessThanOrEqualTo(1),$"Right/inside surface mismatch {cases}: {x},{y}");
                    }
                    Assert.That(colors.Any(c=>c.r==0)&&colors.Any(c=>c.r==255),Is.True,"Probe must contain dark earth and visible air.");
                    cases++;
                }
                var cliff=new[]{4,4,4,4,2,2,2,2};
                material.SetVector("_Probe",new Vector4(3.7f,2.4f,3.8f,2.6f));
                SetField(cliff,1,false);byte open=Draw()[32*192+96].r;
                SetField(cliff,1,true);byte closed=Draw()[32*192+96].r;
                Assert.That(open,Is.GreaterThan(100));Assert.That(closed,Is.Zero,"Built wall must stop surface illumination.");
                Assert.That(UnityEditor.ShaderUtil.ShaderHasError(shader),Is.False);
                report.Add($"PASS shared production HLSL: {cases} flat/ascending/descending light/dark cases, left/inside/right translated masks agree; wall blocks exposed face ({open}->{closed}).");
            }
            finally
            {
                for(int i=0;i<textureNames.Length;i++)Shader.SetGlobalTexture(textureNames[i],previousTextures[i]);
                for(int i=0;i<vectorNames.Length;i++)Shader.SetGlobalVector(vectorNames[i],previousVectors[i]);
                Shader.SetGlobalFloat("_DungeonLocalKnowledgeEnabled",enabled);RenderTexture.active=active;
                UnityEngine.Object.DestroyImmediate(material);UnityEngine.Object.DestroyImmediate(shader);
                UnityEngine.Object.DestroyImmediate(field);UnityEngine.Object.DestroyImmediate(knowledge);UnityEngine.Object.DestroyImmediate(heights);
                UnityEngine.Object.DestroyImmediate(pixels);target.Release();UnityEngine.Object.DestroyImmediate(target);
            }
            void SetField(int[] profile,float light,bool wall)
            {
                var f=new Color[64];var k=new Color[64];var h=new Color[48];
                for(int x=0;x<48;x++)h[x]=new Color(profile[x%8],0,0,0);
                for(int y=0;y<8;y++)for(int x=0;x<8;x++)
                {
                    bool air=y>=profile[x];int edges=wall?(x==3?2:x==4?1:0):0;
                    f[y*8+x]=new Color(air?light:0,0,edges/255f,air?1:0);
                    k[y*8+x]=new Color(air?1:0,y==profile[x]?.3f:0,0,0);
                }
                field.SetPixels(f);field.Apply();knowledge.SetPixels(k);knowledge.Apply();heights.SetPixels(h);heights.Apply();
                Shader.SetGlobalVector(vectorNames[2],new Vector4(light,.01f,.3f,0));
            }
            Color32[] Draw()
            {
                Graphics.Blit(Texture2D.whiteTexture,target,material);RenderTexture.active=target;
                pixels.ReadPixels(new Rect(0,0,192,64),0,0);pixels.Apply();return pixels.GetPixels32();
            }
        }

        private static void VerifyExplorationChunkUpdates()
        {
            const int width = 160, height = 96;
            var cells = Enumerable.Repeat(new CellData(TerrainKind.Ground, CellArea.Interior), width * height).ToArray();
            var rock = new CellCoord(18, LocalExploration.ChunkSize - 1);
            cells[rock.Y * width + rock.X] = new CellData(TerrainKind.Ground, CellArea.Blocked, isNaturalTerrain: true);
            var simulation = new WorldGridSimulation(width, height, cells, Array.Empty<BoundaryEdit>(),
                Array.Empty<PlacementRequest>(), Array.Empty<DungeonStory.World.Environment.GasDefinition>());
            var map = new LocalExploration(simulation.Grid);
            map.UseLightingVisibility();
            var changes = new DungeonStory.World.Presentation.LocalExplorationView.ChunkUpdates(width, height);
            int[] Refresh(int expectedMasks = -1)
            {
                var candidates = changes.Collect(map, simulation.Grid.Revision).ToArray();
                int masks = candidates.Count(index => changes.NeedsMaskUpdate(map, index));
                Assert.That(masks, Is.EqualTo(expectedMasks < 0 ? candidates.Length : expectedMasks));
                return candidates;
            }
            void Apply(GridChange change) { map.ApplyTopologyChange(change); changes.MarkChange(change); }
            GridChange SetEdge(int x, int y, BoundaryAxis axis, BoundaryKind kind)
            {
                var edits = new[] { new BoundaryEdit(new BoundaryCoord(x, y, axis), new CellBoundary(kind)) };
                Assert.That(simulation.TryChangeBoundaries(edits, out var change, out var failure), Is.True, failure.ToString());
                return change;
            }

            int initial = Refresh().Length;
            Assert.That(initial, Is.EqualTo(changes.Count));
            Assert.That(Refresh(), Is.Empty);
            Apply(SetEdge(3, 1, BoundaryAxis.Vertical, BoundaryKind.Wall));
            int unseen = Refresh().Length;
            Assert.That(unseen, Is.Zero, "An unseen wall does not change the silhouette or a remembered cell.");
            Apply(SetEdge(33, 1, BoundaryAxis.Horizontal, BoundaryKind.Floor));
            Assert.That(Refresh(), Is.EqualTo(new[] { 2 }));
            Assert.That(simulation.TryExcavate(rock, out var excavation, out var error), Is.True, error.ToString());
            Apply(excavation);
            Assert.That(Refresh(), Is.EqualTo(new[] { 1, changes.Columns + 1 }), "Also refresh the floor lip across a chunk boundary.");
            var lighting = new float[cells.Length];
            lighting[width + 3] = 100;
            map.UpdateIllumination(lighting, 1);
            Assert.That(Refresh(), Is.EqualTo(new[] { 0 }));
            Apply(SetEdge(3, 1, BoundaryAxis.Vertical, BoundaryKind.Open));
            map.UpdateIllumination(lighting, 1);
            int observed = Refresh(expectedMasks: 0).Length;
            Assert.That(observed, Is.EqualTo(1));
            SetEdge(20, 1, BoundaryAxis.Horizontal, BoundaryKind.Floor);
            Assert.That(Refresh().Length, Is.EqualTo(initial), "Missing notifications require a full refresh.");
            File.WriteAllText(EvidencePath("exploration-chunks.txt"),
                $"PASS {width}x{height}: initial={initial} darkWall={unseen} knownWall={observed} floor=1 excavation=2 lighting=1 missedEvent={initial} knownWallMasks=0.");
        }

        public static void VerifyLocalExplorationContracts()
        {
            RequireBatch();
            var report = new List<string>();
            foreach (var type in new[] { typeof(DungeonStory.Tests.ExplorationContracts.LocalExplorationContractTests),
                typeof(DungeonStory.Tests.WorldContracts.TraversalCellAccessContractTests),
                typeof(DungeonStory.Tests.WorldContracts.PendingExcavationPlanContractTests),
                typeof(DungeonStory.Tests.WorldContracts.UndergroundHarvestContractTests),
                typeof(DungeonStory.Tests.WorldContracts.GroundProductionContractTests) })
                report.AddRange(RunContractFixture(type));
            DungeonStory.Tests.WorldContracts.BuildSiteOwnershipTests.SingleCellSiteCanBeBuiltFromSupportedUpperBankButNotThroughWall();
            DungeonStory.Tests.WorldContracts.BuildSiteOwnershipTests.OnlyAvailableMaterialAndQualifiedLabourCanCompleteAStage();
            report.Add("PASS construction slope approach, wall rejection and material/labour ownership");
            var lightTests = new DungeonStory.Tests.WorldContracts.EnvironmentEmissionTests();
            lightTests.CaveOpeningAndClosingPublishSettledLightWithoutAdvancingTime();
            lightTests.LampSwitchAndRemovalSettleWithinFirstSubstep();
            lightTests.UnlitInteriorStartsDarkAndLampRemovalDecaysToDarkness();
            lightTests.OpeningCaveReceivesAttenuatedEntranceLightWithoutWholeRoomDaylight();
            lightTests.LightSourceRadiusRespectsWallLineOfSightAndRefreshesWhenWallOpens();
            report.Add("PASS physical light: instantaneous cave opening/closure and lamp switch/removal, stable spatial attenuation, wall occlusion");
            File.WriteAllLines(EvidencePath("exploration-contracts.txt"), report);
            Assert.That(report.All(line => line.StartsWith("PASS ")), Is.True, string.Join("\n", report));
        }

        private static IEnumerator CaptureLightVisibility()
        {
            const int width = 1280, height = 720;
            var camera = host.WorldCamera;
            var cave = new CellCoord(42, 12);
            Assert.That(host.World.Grid.TryGetCell(cave,out var terrain) && terrain.IsNaturalCavity, Is.True);
            var before = GridWorldPersistence.Capture(host.World);
            Assert.That(host.World.Exploration, Is.Not.Null);
            var target = new RenderTexture(width,height,24); target.Create();
            var pixels = new Texture2D(width,height,TextureFormat.RGB24,false);
            var trace = new List<string> { "frame\tseconds\tstage\tlight\tknowledge\tnearbyResidents" };
            string folder=EvidencePath("light-visibility-frames");Directory.CreateDirectory(folder);
            int frame=0; double began=Time.realtimeSinceStartupAsDouble;
            float daytime=0;
            try
            {
                foreach (string stage in new[] { "surface-day", "surface-night", "cave-dark", "cave-light-on", "cave-light-off" })
                {
                    bool underground=stage.StartsWith("cave");
                    var checkpoint=GridWorldPersistence.Capture(host.World);
                    checkpoint.calendar.elapsedSeconds=stage=="surface-day" ? 0 : checkpoint.calendar.secondsPerDay * .5;
                    Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint,host.World,out var restored,out var failure),Is.True,failure);
                    host.ReplaceWorld(restored,host.Coordinates);host.SetSimulationSpeed(0);
                    var world=host.World;
                    var sample=underground ? cave : new CellCoord(82,29);
                    camera.orthographicSize=underground ? 6 : 9;
                    camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(underground ? 42 : 82,underground ? 12 : 26,-10));
                    var sources=new List<DungeonStory.World.Environment.EnvironmentSource>();
                    for(int i=0;i<host.EnvironmentInputs.SourceCount;i++) sources.Add(host.EnvironmentInputs.GetSource(i));
                    if(stage=="cave-light-on") sources.Add(new DungeonStory.World.Environment.EnvironmentSource(cave,"light",85,6));
                    var inputs=host.EnvironmentInputs.WithSources(sources);
                    // Controlled lighting/time fixture; terrain, residents and exploration are never fabricated.
                    int count=stage=="cave-light-off" ? 280 : 120;
                    double next=Time.realtimeSinceStartupAsDouble;
                    for(int i=0;i<count;i++)
                    {
                        world.Tick(stage=="cave-light-off" ? .5 : .25,inputs);
                        while(Time.realtimeSinceStartupAsDouble<next) yield return null;
                        yield return null;
                        var previous=RenderTexture.active;
                        try
                        {
                            UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,
                                new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination=target });
                            RenderTexture.active=target; pixels.ReadPixels(new Rect(0,0,width,height),0,0);pixels.Apply();
                            File.WriteAllBytes(Path.Combine(folder,$"{frame:D5}.png"),pixels.EncodeToPNG());
                        }
                        finally { RenderTexture.active=previous; }
                        Assert.That(world.Environment.Query.TryGetValue("light",sample,out float light),Is.True);
                        int nearby=world.Construction.Workforce.WorkerSnapshots.Count(w=>Math.Abs(w.Cell.X-sample.X)<=10 && Math.Abs(w.Cell.Y-sample.Y)<=10);
                        Assert.That(nearby,Is.Zero,"Camera proof must not rely on a nearby resident.");
                        trace.Add($"{frame++}\t{Time.realtimeSinceStartupAsDouble-began:F3}\t{stage}\t{light:F3}\t{world.Exploration.Read(sample)}\t{nearby}");
                        next+=.05;
                    }
                    Assert.That(world.Environment.Query.TryGetValue("light",sample,out float finalLight),Is.True);
                    if(stage=="surface-day") daytime=finalLight;
                    if(stage=="surface-night") Assert.That(finalLight,Is.LessThan(daytime),"Night must reduce actual illumination.");
                    if(stage=="surface-day" || stage=="cave-light-on") Assert.That(world.Exploration.Read(sample),Is.EqualTo(CellKnowledge.Visible));
                    if(stage=="cave-dark" || stage=="cave-light-off") Assert.That(world.Exploration.Read(sample),Is.Not.EqualTo(CellKnowledge.Visible));
                    if(stage=="cave-light-off") Assert.That(world.Exploration.Read(sample),Is.EqualTo(CellKnowledge.Remembered));
                    SaveDemoGame("visibility-"+stage+".png");
                    VerifyExplorationGpuMask();
                }
                File.WriteAllText(EvidencePath("light-visibility-result.txt"),"PASS actual demo day/night, underground source on/off, zero nearby residents, retained discovery and GPU mask. Controlled calendar/source inputs; simulation advances 5x (off decay 10x); frames captured at 20fps.\n");
            }
            finally
            {
                host.SetSimulationSpeed(0);
                File.WriteAllLines(EvidencePath("light-visibility-trace.tsv"),trace);
                UnityEngine.Object.DestroyImmediate(pixels);target.Release();UnityEngine.Object.DestroyImmediate(target);
            }
        }

        private static IEnumerator CaptureLocalExploration()
        {
            var world = host.World;
            Assert.That(world.Exploration, Is.Not.Null);
            world.Tick(0, host.EnvironmentInputs);
            int CountKnown() => Enumerable.Range(0, host.World.Grid.CellCount).Count(i =>
                host.World.Exploration.Read(new CellCoord(i % world.Grid.Width, i / world.Grid.Width)) != CellKnowledge.Unknown);
            int initial = CountKnown();
            Assert.That(initial, Is.GreaterThan(0).And.LessThan(world.Grid.CellCount));
            host.WorldCamera.orthographicSize = 9;
            host.WorldCamera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(27, 24, -10));
            for (int i = 0; i < 8; i++) yield return null;
            SaveDemoGame("exploration-initial.png");
            var area = new List<CellCoord>();
            for (int y = 22; y <= 25; y++)
                for (int x = 0; x <= 41; x++) area.Add(new CellCoord(x, y));
            Assert.That(world.Exploration.TryRequestSurvey(area, out var order, out var reason), Is.True, reason);
            File.WriteAllText(EvidencePath("exploration-before.json"), JsonUtility.ToJson(GridWorldPersistence.Capture(world), true));
            var saved = GridWorldPersistence.Capture(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var failure), Is.True, failure);
            host.ReplaceWorld(restored, host.Coordinates);
            Assert.That(CountKnown(), Is.EqualTo(initial), "Restoration must retain knowledge, not reveal the map.");
            var orders = new List<SurveyOrderSnapshot>();
            restored.Exploration.CopySurveyOrders(orders);
            Assert.That(orders.Count, Is.EqualTo(1));
            host.SetSimulationSpeed(3);
            double start = Time.realtimeSinceStartupAsDouble;
            string frames = EvidencePath("exploration-frames");
            Directory.CreateDirectory(frames);
            var captureTarget = new RenderTexture(960, 540, 24);
            captureTarget.Create();
            var captureImage = new Texture2D(960, 540, TextureFormat.RGB24, false);
            int frame = 0;
            double nextCapture = start;
            var trace = new List<string> { "seconds\tknown\tresidents\tsurvey" };
            var surveyingCells = new Dictionary<string, HashSet<CellCoord>>();
            bool SurveyMoved() => surveyingCells.Values.Any(cells => cells.Count > 1);
            try
            {
                while (Time.realtimeSinceStartupAsDouble - start < 25)
                {
                    yield return null;
                    if (Time.realtimeSinceStartupAsDouble >= nextCapture)
                    {
                        var previousTarget = host.WorldCamera.targetTexture;
                        var previousActive = RenderTexture.active;
                        try
                        {
                            host.WorldCamera.targetTexture = captureTarget;
                            UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(host.WorldCamera,
                                new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = captureTarget });
                            RenderTexture.active = captureTarget;
                            captureImage.ReadPixels(new Rect(0, 0, 960, 540), 0, 0);
                            captureImage.Apply();
                            File.WriteAllBytes(Path.Combine(frames, $"{frame++:D5}.png"), captureImage.EncodeToPNG());
                        }
                        finally { host.WorldCamera.targetTexture = previousTarget; RenderTexture.active = previousActive; }
                        foreach (var worker in host.World.Construction.Workforce.WorkerSnapshots)
                            if (host.World.Residents.TryRead(worker.Id, out var resident) && resident.ActivityId == "activity:survey")
                            {
                                if (!surveyingCells.TryGetValue(worker.Id, out var visited)) surveyingCells.Add(worker.Id, visited = new HashSet<CellCoord>());
                                visited.Add(worker.Cell);
                            }
                        orders.Clear(); host.World.Exploration.CopySurveyOrders(orders);
                        trace.Add($"{Time.realtimeSinceStartupAsDouble-start:F3}\t{CountKnown()}\t" + string.Join(";", host.World.Construction.Workforce.WorkerSnapshots.Select(worker =>
                            host.World.Residents.TryRead(worker.Id, out var resident) ? $"{worker.Id}:{worker.Cell}:{resident.ActivityId}:{resident.Action}" : worker.Id)) + "\t" +
                            string.Join(";", orders.Select(o => $"{o.ResidentId}:{o.Destination}:{o.Status}")));
                        nextCapture += .05;
                    }
                    if (Time.realtimeSinceStartupAsDouble - start > 10 && SurveyMoved() && host.World.Exploration.Read(new CellCoord(41,24)) != CellKnowledge.Unknown) break;
                }
            }
            finally
            {
                File.WriteAllLines(EvidencePath("exploration-trace.tsv"), trace);
                UnityEngine.Object.DestroyImmediate(captureImage); captureTarget.Release(); UnityEngine.Object.DestroyImmediate(captureTarget);
            }
            host.SetSimulationSpeed(0);
            SaveDemoGame("exploration-survey.png");
            VerifyExplorationGpuMask();
            File.WriteAllText(EvidencePath("exploration-operation.txt"), $"Initial known={initial}; after autonomous survey={CountKnown()}\n" +
                string.Join("\n", host.World.Construction.Workforce.WorkerSnapshots.Select(w => $"{w.Id}: {w.Cell} {w.Stage}")));
            Assert.That(CountKnown(), Is.GreaterThan(initial), "Residents must physically walk and reveal new cells.");
            Assert.That(SurveyMoved(), Is.True, "A resident must move while executing the survey activity, not only ordinary work.");
            Assert.That(host.World.Exploration.Read(new CellCoord(41,24)), Is.Not.EqualTo(CellKnowledge.Unknown), "The designated excavation entrance must be observed before cancelling its survey.");
            Assert.That(host.World.Exploration.TryCancelSurvey(order, out reason), Is.True, reason);
            int beforeCancel = CountKnown();
            Assert.That(host.World.Exploration.TryCancelSurvey(order, out _), Is.False);
            Assert.That(CountKnown(), Is.EqualTo(beforeCancel));
            var excavation = CaptureExplorationExcavation();
            try { while (excavation.MoveNext()) yield return excavation.Current; }
            finally { (excavation as IDisposable)?.Dispose(); }
        }

        private static void VerifyExplorationGpuMask()
        {
            var world = host.World;
            var source = Resources.FindObjectsOfTypeAll<Texture2D>().Single(texture => texture.name=="Local knowledge visibility");
            var target = new RenderTexture(world.Grid.Width,world.Grid.Height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.Linear);
            target.Create();
            var pixels = new Texture2D(world.Grid.Width,world.Grid.Height,TextureFormat.RGBA32,false,true);
            var previous = RenderTexture.active;
            try
            {
                Graphics.Blit(source,target);RenderTexture.active=target;
                pixels.ReadPixels(new Rect(0,0,world.Grid.Width,world.Grid.Height),0,0);pixels.Apply();
                var values=pixels.GetPixels32();
                for(int y=0;y<world.Grid.Height;y++) for(int x=0;x<world.Grid.Width;x++)
                {
                    var cell=new CellCoord(x,y);int actual=values[y*world.Grid.Width+x].r;
                    var known=world.Exploration.Read(cell);
                    Assert.That(known==CellKnowledge.Unknown ? actual==0 : known==CellKnowledge.Visible ? actual>191 : actual>63 && actual<192,
                        Is.True,$"GPU visibility differs at {cell}: {known}/{actual}");
                }
                File.WriteAllBytes(EvidencePath("exploration-gpu-mask.png"),pixels.EncodeToPNG());
            }
            finally { RenderTexture.active=previous;UnityEngine.Object.DestroyImmediate(pixels);target.Release();UnityEngine.Object.DestroyImmediate(target); }
        }

        private static IEnumerator CaptureExplorationExcavation()
        {
            var discoveryRecords = new List<string>();
            var recordedDiscoveries = new HashSet<long>();
            void WatchDiscoveries()
            {
                var observedWorld = host.World;
                observedWorld.Exploration.DiscoveryRecorded += discovery =>
                {
                    Assert.That(recordedDiscoveries.Add(discovery.Id), Is.True, "A restored discovery must not publish twice.");
                    Assert.That(discovery.ObserverId, Is.Not.Null.And.Not.Empty);
                    string label = discovery.Kind == DiscoveryKind.Cavity ? "지하 공동 발견" : "수역 발견";
                    var entries = observedWorld.Residents.GetRecentActivity(discovery.ObserverId);
                    Assert.That(entries.Any(entry => entry.Description.Contains(label)), Is.True, "Discovery must reach the actual observer's journal.");
                    discoveryRecords.Add($"{discovery.Id}: {discovery.Kind}; observer={discovery.ObserverId}; cell={discovery.ObservationCell}");
                };
            }
            // Controlled player designations in the real seeded demo; no terrain or actor position is changed here.
            var targets = new List<CellCoord>();
            // Descend from the home-facing slope. Each finished column keeps the previous
            // column's footing; the cut ends at the natural cave lip rather than undercutting
            // its own return ramp. Coordinates are controlled player input, not terrain edits.
            for (int x = 41; x <= 54; x++)
                for (int y = 24 - (x - 41); y < 27 - (x - 41); y++) targets.Add(new CellCoord(x, y));
            foreach (var cell in targets) Assert.That(host.World.Construction.Ground.TryRequestExcavationPlan(cell), Is.True);
            foreach (string resident in host.World.Residents.EnrolledResidents)
                Assert.That(host.World.Residents.TrySetWorkPriority(resident, DungeonStory.World.Residents.ResidentWorkKinds.Harvesting, 1), Is.True);
            var original = targets.Where(c => host.World.Grid.TryGetCell(c, out var data) && data.Area == CellArea.Blocked).ToArray();
            int Dug() => original.Count(c => host.World.Grid.TryGetCell(c, out var data) && data.IsExcavated);
            int ObservedCaves() => Enumerable.Range(0, host.World.Grid.CellCount).Count(i =>
                host.World.Exploration.TryReadRemembered(new CellCoord(i % host.World.Grid.Width, i / host.World.Grid.Width), out var cell) && cell.Data.IsNaturalCavity && !cell.Data.IsExcavated);
            var saved = GridWorldPersistence.Capture(host.World);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, host.World, out var restored, out var failure), Is.True, failure);
            host.ReplaceWorld(restored, host.Coordinates);
            WatchDiscoveries();
            Assert.That(host.World.Construction.Ground.PendingExcavationPlans.Count, Is.EqualTo(targets.Count));
            host.WorldCamera.orthographicSize = 8;
            host.WorldCamera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(46, 20, -10));
            for (int i = 0; i < 8; i++) yield return null;
            SaveDemoGame("exploration-dig-planned.png");
            host.SetSimulationSpeed(1);
            double start = Time.realtimeSinceStartupAsDouble, nextCapture = start;
            // One full day plus the remaining daytime work: residents keep their normal sleep/needs.
            double observationSeconds = 8 + saved.calendar.secondsPerDay * 1.25 / 4;
            string folder = EvidencePath("exploration-dig-frames"); Directory.CreateDirectory(folder);
            var target = new RenderTexture(960, 540, 24); target.Create();
            var pixels = new Texture2D(960, 540, TextureFormat.RGB24, false);
            var trace = new List<string> { "seconds\tdug\tcaveCells\tpending\tworkers\tsurveys\tspeed" };
            var surveys = new List<SurveyOrderSnapshot>();
            int frame = 0; bool resumed = false, diagnosed = false, accelerated = false;
            try
            {
                while (Time.realtimeSinceStartupAsDouble-start < observationSeconds)
                {
                    yield return null;
                    if (!accelerated && Time.realtimeSinceStartupAsDouble-start >= 8)
                    { host.SetSimulationSpeed(4); accelerated = true; }
                    if (!diagnosed && Time.realtimeSinceStartupAsDouble-start > 10)
                    {
                        diagnosed = true;
                        File.WriteAllText(EvidencePath("exploration-dig-state.json"), JsonUtility.ToJson(GridWorldPersistence.Capture(host.World), true));
                        var checks = new List<string>();
                        foreach (var worker in host.World.Construction.Workforce.WorkerSnapshots)
                        {
                            if (!host.World.Construction.Workforce.TryReadTraversalPolicy(worker.Id, out var policy)) continue;
                            for (int y=22; y<=26; y++) for (int x=34; x<=40; x++)
                            {
                                var cell = new CellCoord(x,y);
                                checks.Add($"{worker.Id} {worker.Cell} -> {cell}: known={host.World.Exploration.Read(cell)} allowed={host.World.Exploration.IsWorkAllowed(cell)} occupy={host.World.Navigation.CanOccupy(cell,policy)} route={host.World.Navigation.FindPath(worker.Cell,cell,policy).Status} survey={host.World.Navigation.FindPath(worker.Cell,cell,policy.WithCellAccess(TraversalAccessScope.Survey)).Status}");
                            }
                        }
                        File.WriteAllLines(EvidencePath("exploration-dig-access.txt"),checks);
                    }
                    if (!resumed && Dug() > 0)
                    {
                        int dug = Dug(); var checkpoint = GridWorldPersistence.Capture(host.World);
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint, host.World, out var next, out failure), Is.True, failure);
                        host.ReplaceWorld(next, host.Coordinates); Assert.That(Dug(), Is.EqualTo(dug)); resumed = true;
                        WatchDiscoveries();
                    }
                    if (Time.realtimeSinceStartupAsDouble >= nextCapture)
                    {
                        var previous = RenderTexture.active;
                        try
                        {
                            UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(host.WorldCamera,
                                new UnityEngine.Rendering.RenderPipeline.StandardRequest { destination = target });
                            RenderTexture.active = target; pixels.ReadPixels(new Rect(0,0,960,540),0,0); pixels.Apply();
                            File.WriteAllBytes(Path.Combine(folder,$"{frame++:D5}.png"),pixels.EncodeToPNG());
                        }
                        finally { RenderTexture.active = previous; }
                        surveys.Clear();host.World.Exploration.CopySurveyOrders(surveys);
                        trace.Add($"{Time.realtimeSinceStartupAsDouble-start:F3}\t{Dug()}\t{ObservedCaves()}\t{host.World.Construction.Ground.PendingExcavationPlans.Count}\t"+
                            string.Join(";",host.World.Construction.Workforce.WorkerSnapshots.Select(w=>host.World.Residents.TryRead(w.Id,out var resident)
                                ? $"{w.Id}:{w.Cell}:{w.Stage}:{resident.ActivityId}:{resident.Action}" : w.Id))+"\t"+
                            string.Join(";",surveys.Select(o=>$"{o.ResidentId}:{o.Destination}:{o.Status}"))+"\t"+(accelerated ? "4" : "1"));
                        nextCapture += .05;
                    }
                    if (Dug()==original.Length && ObservedCaves()>0) break;
                }
            }
            finally
            {
                host.SetSimulationSpeed(0); File.WriteAllLines(EvidencePath("exploration-dig-trace.tsv"),trace);
                File.WriteAllLines(EvidencePath("exploration-discovery-journals.txt"),discoveryRecords);
                File.WriteAllText(EvidencePath("exploration-dig-final.json"),JsonUtility.ToJson(GridWorldPersistence.Capture(host.World),true));
                var access = new List<string>();
                foreach (var worker in host.World.Construction.Workforce.WorkerSnapshots)
                {
                    if (!host.World.Construction.Workforce.TryReadTraversalPolicy(worker.Id,out var policy)) continue;
                    access.Add($"{worker.Id} {worker.Cell} -> home: {host.World.Navigation.FindPath(worker.Cell,new CellCoord(30,24),policy).Status}; care={host.World.Navigation.FindPath(worker.Cell,new CellCoord(30,24),policy.WithCellAccess(TraversalAccessScope.CareReturn)).Status}");
                    for (int y=20;y<=28;y++) for(int x=44;x<=50;x++)
                    {
                        var cell=new CellCoord(x,y);
                        host.World.Grid.TryGetCell(cell,out var data);
                        bool nodeExists=host.World.Construction.Ground.TryReadNode(cell,out var node);
                        access.Add($"{worker.Id} -> {cell}: area={data.Area} dug={data.IsExcavated} known={host.World.Exploration.Read(cell)} allow={host.World.Exploration.IsWorkAllowed(cell)} occupy={host.World.Navigation.CanOccupy(cell,policy)} route={host.World.Navigation.FindPath(worker.Cell,cell,policy).Status} node={nodeExists} ordered={(nodeExists ? node.OrderedUnits : 0)}");
                    }
                }
                File.WriteAllLines(EvidencePath("exploration-final-access.txt"),access);
                UnityEngine.Object.DestroyImmediate(pixels);target.Release();UnityEngine.Object.DestroyImmediate(target);
                SaveDemoGame("exploration-dig-result.png");
            }
            Assert.That(Dug(), Is.EqualTo(original.Length), "Every designated rock must be mined through ordinary work.");
            Assert.That(ObservedCaves(), Is.GreaterThan(0), "The opened cave must be observed through actual resident sight.");
            Assert.That(resumed, Is.True, "Excavation must continue after its intermediate checkpoint.");
            host.WorldCamera.orthographicSize = 5.5f;
            host.WorldCamera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(51,13,-10));
            for(int i=0;i<8;i++) yield return null;
            SaveDemoGame("exploration-cave-close.png");
        }
    }
}
