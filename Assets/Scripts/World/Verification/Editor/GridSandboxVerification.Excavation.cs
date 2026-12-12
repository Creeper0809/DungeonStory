using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.World.Construction;
using DungeonStory.World.Persistence;
using DungeonStory.World.Navigation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureExcavation(VisualElement root)
        {
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_UNDERGROUND")=="1" || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LEDGE")=="1")
            {
                var underground=CaptureUndergroundExcavation(root);
                try { while(underground.MoveNext()) yield return underground.Current; }
                finally { (underground as IDisposable)?.Dispose(); }
                yield break;
            }
            const int baseX=37;
            int baseY=UnityEditor.AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.WorldSiteArtSO>("Assets/Settings/World/Demo/DemoSiteArt.asset").LandscapeSurfaceRow;
            double deadline=Time.realtimeSinceStartupAsDouble+155;
            string currentPhase="initialization";
            bool passed=false;
            void CheckDeadline(string phase)
            {
                currentPhase=phase;
                if (Time.realtimeSinceStartupAsDouble>deadline)
                    throw new TimeoutException("Excavation "+phase+": "+string.Join(",",host.World.Construction.Workforce.WorkerSnapshots.Select(w=>$"{w.Id}:{w.Stage}:{w.Cell}:bag={w.Bag.CountedTotal}")));
            }
            var cells=new[] { new CellCoord(baseX,baseY),new CellCoord(baseX+1,baseY),new CellCoord(baseX,baseY+1),new CellCoord(baseX+1,baseY+1) };
            var initial=host.World.Construction.Ground.NodeSnapshots.Where(n=>cells.Contains(n.Cell)).ToArray();
            Assert.That(initial.Length,Is.EqualTo(4));
            Assert.That(initial.All(n=>n.ExcavatesTerrain && n.OrderedUnits==0),Is.True);
            var items=initial.Select(n=>n.Item).Distinct().ToArray();
            int Stock(string item)=>host.World.Facilities.Snapshots.Sum(s=>s.Inventory.Count(item));
            int Physical(string item)=>Stock(item)+host.World.Construction.Ground.PileSnapshots.Sum(p=>p.Inventory.Count(item))+
                host.World.Construction.Workforce.WorkerSnapshots.Sum(w=>w.Bag.Count(item));
            int Total(string item)=>Physical(item)+host.World.Construction.Ground.NodeSnapshots.Where(n=>n.Item==item).Sum(n=>n.Units);
            var totals=items.ToDictionary(i=>i,Total);
            var before=items.ToDictionary(i=>i,Stock);
            var yields=items.ToDictionary(i=>i,i=>initial.Where(n=>n.Item==i).Sum(n=>n.Units));
            void Conserve() { foreach (var item in items) Assert.That(Total(item),Is.EqualTo(totals[item]),"Node/pile/bag/storage conservation: "+item); }
            void Restore()
            {
                var source=host.World;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(GridWorldPersistence.Capture(source),source,out var next,out var failure),Is.True,failure);
                host.ReplaceWorld(next,host.Coordinates);
                Conserve();
            }
            void Click(string id)
            {
                var button=root.Q<Button>(id); Assert.That(button,Is.Not.Null,id);
                using var e=NavigationSubmitEvent.GetPooled(); e.target=button; button.SendEvent(e);
            }
            var camera=host.WorldCamera;
            var previous=camera.targetTexture;
            var background=InputSystem.settings.backgroundBehavior;
            var editorInput=InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode=InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var mouse=InputSystem.AddDevice<Mouse>("ExcavationQA");
            var frames=new List<byte[]>(300);
            var stamps=new List<double>(300);
            var trace=new List<string>();
            int loadedFrames=0;
            int filmedStockIncrease=0;
            RenderTexture scene=null;
            Texture2D pixels=null;
            void Snapshot(string phase)
            {
                currentPhase=phase;
                File.WriteAllText(EvidencePath("excavation-"+phase+"-world.json"),JsonUtility.ToJson(GridWorldPersistence.Capture(host.World),true));
                File.WriteAllText(EvidencePath("excavation-"+phase+"-nodes.tsv"),"cell\tdefinition\tunits\tordered\n"+
                    string.Join("\n",host.World.Construction.Ground.NodeSnapshots.Select(n=>$"{n.Cell}\t{n.DefinitionId}\t{n.Units}\t{n.OrderedUnits}")));
                var target=camera.targetTexture;
                camera.targetTexture=uiTarget;
                try { SaveDemoGame("excavation-"+phase+".png"); }
                finally { camera.targetTexture=target; }
            }
            void DumpFrames()
            {
                string folder=EvidencePath("excavation-frames"); Directory.CreateDirectory(folder);
                if(pixels!=null)
                    for(int i=0;i<frames.Count;i++)
                    { pixels.LoadRawTextureData(frames[i]); File.WriteAllBytes(Path.Combine(folder,i.ToString("D3")+".png"),pixels.EncodeToPNG()); }
                File.WriteAllLines(Path.Combine(folder,"timestamps.txt"),stamps.Select(t=>t.ToString("R",CultureInfo.InvariantCulture)));
                File.WriteAllText(EvidencePath("excavation-trace.tsv"),"frame\tseconds\tphase\tstorage\tworkers\n"+string.Join("\n",trace));
            }
            IEnumerable Drag(CellCoord from,CellCoord to)
            {
                Vector2 ScreenPoint(CellCoord c)=>camera.WorldToScreenPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(c.X+.5f,c.Y+.5f,0)));
                InputSystem.QueueStateEvent(mouse,new MouseState { position=ScreenPoint(from) }.WithButton(MouseButton.Left));
                for(int i=0;i<6;i++) yield return null;
                InputSystem.QueueStateEvent(mouse,new MouseState { position=ScreenPoint(to) }.WithButton(MouseButton.Left));
                for(int i=0;i<6;i++) yield return null;
                InputSystem.QueueStateEvent(mouse,new MouseState { position=ScreenPoint(to) });
                for(int i=0;i<6;i++) yield return null;
            }
            void AssertOrders(bool ordered)
            {
                foreach(var node in initial)
                {
                    Assert.That(host.World.Construction.Ground.TryReadNode(node.Cell,out var current),Is.True);
                    Assert.That(current.OrderedUnits,Is.EqualTo(ordered ? node.Units : 0),node.Cell.ToString());
                }
            }
            bool Digging()=>host.World.Construction.Workforce.WorkerSnapshots.Any(w=>w.Stage==ConstructionWorkerStage.Harvesting && w.Cell.X>=baseX-1);
            string Carrier()=>host.World.Construction.Workforce.WorkerSnapshots.Where(w=>items.Any(i=>w.Bag.Count(i)>0)).Select(w=>w.Id).FirstOrDefault();
            IEnumerable Film(int count,string phase,string follow=null)
            {
                double start=Time.realtimeSinceStartupAsDouble;
                int stockAtStart=items.Sum(Stock);
                for(int i=0;i<count;i++)
                {
                    CheckDeadline(phase);
                    while(Time.realtimeSinceStartupAsDouble<start+i/25.0) yield return null;
                    if(follow!=null)
                    {
                        var worker=host.World.Construction.Workforce.WorkerSnapshots.First(w=>w.Id==follow);
                        if(items.Any(item=>worker.Bag.Count(item)>0)) loadedFrames++;
                        camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(worker.Cell.X+.5f,worker.Cell.Y+2,-10));
                    }
                    if(follow!=null) filmedStockIncrease=Math.Max(filmedStockIncrease,items.Sum(Stock)-stockAtStart);
                    camera.Render();
                    var active=RenderTexture.active; RenderTexture.active=scene;
                    try { pixels.ReadPixels(new Rect(0,0,640,360),0,0,false); }
                    finally { RenderTexture.active=active; }
                    double stamp=Time.realtimeSinceStartupAsDouble;
                    frames.Add(pixels.GetRawTextureData<byte>().ToArray()); stamps.Add(stamp);
                    trace.Add($"{frames.Count-1}\t{stamp.ToString("R",CultureInfo.InvariantCulture)}\t{phase}\t{items.Sum(Stock)}\t"+
                        string.Join(";",host.World.Construction.Workforce.WorkerSnapshots.Where(w=>w.Cell.X>=baseX-4 || w.Id==follow).Select(w=>$"{w.Id}:{w.Stage}:{w.Cell}:bag={w.Bag.CountedTotal}")));
                    Conserve();
                    yield return null;
                }
            }
            try
            {
                host.SetSimulationSpeed(0);
                camera.targetTexture=uiTarget;
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(baseX-1,baseY+3,-10));
                camera.orthographicSize=12;
                for(int i=0;i<6;i++) yield return null;
                Click("orders-open"); Click("orders-excavate");
                foreach(var step in Drag(cells[0],cells[3])) yield return step;
                AssertOrders(true);
                foreach(var step in Drag(cells[3],cells[0])) yield return step;
                AssertOrders(true);
                Click("orders-harvest-cancel");
                foreach(var step in Drag(cells[0],cells[3])) yield return step;
                AssertOrders(false); Conserve();
                Click("orders-excavate");
                foreach(var step in Drag(cells[0],cells[3])) yield return step;
                AssertOrders(true); Click("orders-close");
                Snapshot("designated");
                host.SetSimulationSpeed(4);
                while(!Digging()) { CheckDeadline("arrival/start"); yield return null; }
                host.SetSimulationSpeed(0);
                Assert.That(initial.Any(n=>host.World.Construction.Ground.TryReadNode(n.Cell,out _)),Is.True,"Checkpoint must precede completion.");
                Conserve(); Snapshot("before-mid-restore"); Restore();
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(baseX+.5f,baseY+1.5f,-10));
                camera.orthographicSize=6;
                Snapshot("after-mid-restore");
                for(int i=0;i<8;i++) yield return null;
                Snapshot("restored-working");
                scene=new RenderTexture(640,360,24) { filterMode=FilterMode.Point }; scene.Create();
                pixels=new Texture2D(640,360,TextureFormat.RGB24,false);
                camera.targetTexture=scene; host.SetSimulationSpeed(1);
                foreach(var step in Film(120,"excavation")) yield return step;
                host.SetSimulationSpeed(0); Snapshot("after-film-120");
                host.SetSimulationSpeed(4);
                double pickupDeadline=Time.realtimeSinceStartupAsDouble+15;
                string carrier;
                while((carrier=Carrier())==null)
                {
                    CheckDeadline("pickup");
                    if(Time.realtimeSinceStartupAsDouble>pickupDeadline)
                    {
                        host.SetSimulationSpeed(0); Snapshot("pickup-failed");
                        File.WriteAllText(EvidencePath("excavation-failure.txt"),"FAIL pickup: no resident carried excavation output within 15 seconds after the first film. Full world DTO includes nodes, workers, Residents and reservations.\n");
                        throw new TimeoutException("Excavation pickup: no cargo within 15 seconds; see excavation-pickup-failed-world.json and partial frames.");
                    }
                    yield return null;
                }
                Snapshot("pickup");
                host.SetSimulationSpeed(1); camera.orthographicSize=5;
                foreach(var step in Film(180,"loaded-travel",carrier)) yield return step;
                Assert.That(loadedFrames,Is.GreaterThan(25),"Film must show actual loaded travel for over one second.");
                host.SetSimulationSpeed(4);
                bool Complete()=>cells.All(c=>!host.World.Construction.Ground.TryReadNode(c,out _)) && items.All(i=>Stock(i)>=before[i]+yields[i]);
                while(!Complete()) { CheckDeadline("completion/delivery"); Conserve(); yield return null; }
                host.SetSimulationSpeed(0); Conserve();
                foreach(var cell in cells)
                    Assert.That(host.World.Grid.TryGetCell(cell,out var terrain) && terrain.Area==CellArea.Interior,Is.True,"Excavated terrain: "+cell);
                var delivered=items.ToDictionary(i=>i,Stock);
                Restore();
                foreach(var cell in cells)
                {
                    Assert.That(host.World.Construction.Ground.TryReadNode(cell,out _),Is.False);
                    Assert.That(host.World.Grid.TryGetCell(cell,out var terrain) && terrain.Area==CellArea.Interior,Is.True);
                }
                foreach(var item in items) Assert.That(Stock(item),Is.EqualTo(delivered[item]),"Completed restore duplicated cargo.");
                for(int i=0;i<8;i++) yield return null;
                camera.targetTexture=uiTarget; camera.orthographicSize=12;
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(baseX-1,baseY+3,-10));
                Snapshot("completed");
                currentPhase="construction-start";
                Assert.That(host.World.Construction.TryStart("qa-excavated-store","demo-start-storage",new CellCoord(baseX,baseY),0,out string buildFailure),Is.True,buildFailure);
                Snapshot("construction-started");
                int woodBefore=Physical("wood");
                host.SetSimulationSpeed(4);
                double buildDeadline=Math.Min(deadline,Time.realtimeSinceStartupAsDouble+30);
                while(!host.World.Facilities.Contains("qa-excavated-store"))
                {
                    CheckDeadline("construction");
                    if(Time.realtimeSinceStartupAsDouble>buildDeadline)
                        throw new TimeoutException("Excavated storage construction did not complete within 30 seconds; see final world dump.");
                    yield return null;
                }
                host.SetSimulationSpeed(0);
                Assert.That(Physical("wood"),Is.EqualTo(woodBefore-4),"Actual construction must consume four transported wood.");
                Snapshot("construction-completed");
                double workFps=119/(stamps[119]-stamps[0]),carryFps=179/(stamps[299]-stamps[120]);
                File.WriteAllText(EvidencePath("excavation.txt"),
                    "PASS actual Demo command UI: 2x2 excavation, reverse duplicate designation, cancellation, redesignation; autonomous arrival/harvest/haul; mid-work and completed restore; four Interior cells; real worker material delivery and storage construction (four wood); node/pile/bag/storage conservation.\n"+
                    "Controlled inputs: paused UI mouse designation, camera framing, 4x approach/completion, 1x recorded segments; no worker teleport or direct harvest.\n"+
                    string.Join("; ",items.Select(i=>$"{i}: storage {before[i]}->{Stock(i)}, selected yield={yields[i]}"))+"\n"+
                    $"Frames=300, 640x360; excavation 120 frames FPS={workFps:F2}; loaded travel 180 frames FPS={carryFps:F2}, loaded frames={loadedFrames}, observed storage increase during travel film={filmedStockIncrease}. Segment boundary includes unrecorded accelerated pickup wait.\n");
                passed=true;
            }
            finally
            {
                host.SetSimulationSpeed(0);
                try
                {
                    try
                    {
                        if(!passed)
                        {
                            string failedAt=currentPhase;
                            File.AppendAllText(EvidencePath("excavation-failure.txt"),$"FAIL stage={failedAt}; frames={frames.Count}; loadedFrames={loadedFrames}. Final world, node table, PNG and partial frames retained.\n");
                            Snapshot("finally-failed");
                        }
                    }
                    finally { DumpFrames(); }
                }
                finally
                {
                    camera.targetTexture=previous;
                    if(scene!=null) { scene.Release(); UnityEngine.Object.DestroyImmediate(scene); }
                    if(pixels!=null) UnityEngine.Object.DestroyImmediate(pixels);
                    InputSystem.RemoveDevice(mouse);
                    InputSystem.settings.backgroundBehavior=background;
                    InputSystem.settings.editorInputBehaviorInPlayMode=editorInput;
                }
            }
        }
        private static IEnumerator CaptureUndergroundExcavation(VisualElement root)
        {
            bool naturalLedges=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LEDGE")=="1";
            const int entranceX=35;
            int surfaceY=UnityEditor.AssetDatabase.LoadAssetAtPath<DungeonStory.World.Content.WorldSiteArtSO>("Assets/Settings/World/Demo/DemoSiteArt.asset").LandscapeSurfaceRow;
            var entrance=new CellCoord(entranceX,surfaceY);
            var first=new CellCoord(entranceX+1,surfaceY-1);
            var corridor=new CellCoord(entranceX,surfaceY-1);
            var second=new CellCoord(entranceX,surfaceY-2);
            var ore=new CellCoord(entranceX-1,surfaceY-2);
            var targets=new[] {first,corridor,second,ore};
            var initial=targets.Select(c=>host.World.Construction.Ground.NodeSnapshots.Single(n=>n.Cell==c)).ToArray();
            Assert.That(initial.All(n=>n.ExcavatesTerrain),Is.True);
            var items=initial.Select(n=>n.Item).Distinct().ToArray();
            int Stock(string item)=>host.World.Facilities.Snapshots.Sum(f=>f.Inventory.Count(item));
            int Total(string item)=>Stock(item)+host.World.Construction.Ground.PileSnapshots.Sum(p=>p.Inventory.Count(item))+
                host.World.Construction.Workforce.WorkerSnapshots.Sum(w=>w.Bag.Count(item))+
                host.World.Construction.Ground.NodeSnapshots.Where(n=>n.Item==item).Sum(n=>n.Units);
            var initialTotal=items.ToDictionary(i=>i,Total);
            var initialStock=items.ToDictionary(i=>i,Stock);
            var outputs=items.ToDictionary(i=>i,i=>initial.Where(n=>n.Item==i).Sum(n=>n.Units));
            void Conserve() { foreach(var item in items) Assert.That(Total(item),Is.EqualTo(initialTotal[item]),item+" conservation"); }
            var camera=host.WorldCamera;
            var previous=camera.targetTexture;
            var background=InputSystem.settings.backgroundBehavior;
            var editorInput=InputSystem.settings.editorInputBehaviorInPlayMode;
            var frames=new List<byte[]>(400);
            var stamps=new List<double>(400);
            var trace=new List<string>(400);
            var inputTrace=new List<string>();
            var movementCounts=new List<(int down,int up)>(400);
            RenderTexture scene=null;
            Texture2D pixels=null;
            double deadline=Time.realtimeSinceStartupAsDouble+155;
            string phase="initial";
            bool passed=false,undergroundCargo=false;
            int loadedFrames=0,filmStockIncrease=0,downwardFrames=0,loadedUpwardFrames=0;
            InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode=InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var mouse=InputSystem.AddDevice<Mouse>("UndergroundExcavationQA");
            Assert.That(mouse.enabled,Is.True,"QA pointer must be enabled after configuring isolated Play input.");
            void Snapshot(string label)
            {
                File.WriteAllText(EvidencePath("underground-"+label+"-world.json"),JsonUtility.ToJson(GridWorldPersistence.Capture(host.World),true));
                SaveDemoGame("underground-"+label+".png");
            }
            void Deadline()
            {
                UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
                if(Time.realtimeSinceStartupAsDouble>deadline) throw new TimeoutException("Underground excavation "+phase);
            }
            void Click(string id)
            {
                var button=root.Q<Button>(id); Assert.That(button,Is.Not.Null,id);
                using var e=NavigationSubmitEvent.GetPooled(); e.target=button; button.SendEvent(e);
            }
            void TracePointer(string stage,Vector2 screen)
            {
                var panelPoint=RuntimePanelUtils.ScreenToPanel(root.panel,new Vector2(screen.x,uiTarget.height-screen.y));
                var hit=root.panel.Pick(panelPoint);
                var ancestry=new List<string>();
                for(var current=hit;current!=null;current=current.parent) ancestry.Add(current.name+":"+current.GetType().Name);
                var plane=new Plane(host.Coordinates.Normal,host.Coordinates.Origin);
                var ray=camera.ScreenPointToRay(screen);
                string mapped=plane.Raycast(ray,out float distance) ? host.Coordinates.WorldToCell(ray.GetPoint(distance)).ToString() : "no-plane-hit";
                var eventSystem=UnityEngine.EventSystems.EventSystem.current;
                inputTrace.Add($"{Time.realtimeSinceStartupAsDouble:R} frame={Time.frameCount} updateMode={InputSystem.settings.updateMode} {stage}: screen={screen} pixelRect={camera.pixelRect} mapped={mapped} selected={host.Selection.SelectedCell} qaMouse={mouse.position.ReadValue()} pressed={mouse.leftButton.isPressed} currentMouse={Mouse.current?.deviceId} eventBlockedDefault={eventSystem?.IsPointerOverGameObject()} eventBlockedQA={eventSystem?.IsPointerOverGameObject(mouse.deviceId)} panelPoint={panelPoint} pick={string.Join("/",ancestry)} actions="+
                    string.Join(";",InputSystem.ListEnabledActions().Where(action=>action.name.StartsWith("Grid ",StringComparison.Ordinal)).Select(action=>$"{action.name}:active={action.activeControl?.path}:device={action.activeControl?.device.deviceId}")));
                File.WriteAllLines(EvidencePath("underground-input-trace.txt"),inputTrace);
            }
            IEnumerable InputFrames()
            {
                int until=Time.frameCount+2;
                while(Time.frameCount<until)
                {
                    Deadline();
                    UnityEditor.EditorApplication.QueuePlayerLoopUpdate();
                    yield return null;
                }
            }
            IEnumerable Designate(CellCoord cell)
            {
                Click("orders-open"); Click("orders-excavate");
                // The command panel changes camera geometry asynchronously through UITK layout.
                foreach(var frame in InputFrames()) yield return frame;
                Vector2 screen=camera.WorldToScreenPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(cell.X+.5f,cell.Y+.5f,0)));
                TracePointer("before-prime",screen);
                InputSystem.QueueStateEvent(mouse,new MouseState {position=screen});
                foreach(var frame in InputFrames()) yield return frame;
                screen=camera.WorldToScreenPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(cell.X+.5f,cell.Y+.5f,0)));
                TracePointer("before-press",screen);
                InputSystem.QueueStateEvent(mouse,new MouseState {position=screen}.WithButton(MouseButton.Left));
                foreach(var frame in InputFrames()) yield return frame;
                TracePointer("pressed",screen);
                InputSystem.QueueStateEvent(mouse,new MouseState {position=screen+Vector2.one*.1f}.WithButton(MouseButton.Left));
                foreach(var frame in InputFrames()) yield return frame;
                InputSystem.QueueStateEvent(mouse,new MouseState {position=screen});
                foreach(var frame in InputFrames()) yield return frame;
                TracePointer("released",screen);
                Assert.That(host.World.Construction.Ground.TryReadNode(cell,out var n) && n.OrderedUnits==n.Units,Is.True,"Real UI designation "+cell+"; selected="+host.Selection.SelectedCell+"; pointer="+screen+"; camera="+camera.pixelRect);
                Click("orders-close");
            }
            IEnumerable Open(CellCoord cell)
            {
                phase="open-"+cell;
                foreach(var step in Designate(cell)) yield return step;
                host.SetSimulationSpeed(4);
                double localDeadline=Math.Min(deadline,Time.realtimeSinceStartupAsDouble+35);
                while(host.World.Construction.Ground.TryReadNode(cell,out _))
                {
                    Deadline();
                    if(Time.realtimeSinceStartupAsDouble>localDeadline) throw new TimeoutException("Underground excavation "+phase+" did not open within 35 seconds.");
                    Conserve(); yield return null;
                }
                host.SetSimulationSpeed(0);
                Assert.That(host.World.Grid.TryGetCell(cell,out var terrain) && terrain.Area==CellArea.Interior,Is.True);
                Snapshot("opened-"+cell.X+"-"+cell.Y);
            }
            void Stairs(CellCoord from,CellCoord to,string id)
            {
                Assert.That(host.World.TryAddTraversalLink(new TraversalLink(id,from,to,TraversalKind.Stairs,800),out var failure),Is.True,failure.ToString());
            }
            IEnumerable Film(int count,string label,string follow=null)
            {
                phase=label;
                double started=Time.realtimeSinceStartupAsDouble;
                int stockAtStart=items.Sum(Stock);
                for(int i=0;i<count;i++)
                {
                    Deadline();
                    while(Time.realtimeSinceStartupAsDouble<started+i/25.0) yield return null;
                    if(label=="ledge-approach" && frames.Count>=100)
                    {
                        frames.RemoveAt(0); stamps.RemoveAt(0); trace.RemoveAt(0);
                        downwardFrames-=movementCounts[0].down;
                        loadedUpwardFrames-=movementCounts[0].up;
                        movementCounts.RemoveAt(0);
                    }
                    int downBefore=downwardFrames,upBefore=loadedUpwardFrames;
                    var workers=host.World.Construction.Workforce.WorkerSnapshots;
                    foreach(var w in workers)
                    {
                        bool loaded=items.Any(item=>w.Bag.Count(item)>0);
                        if(w.Cell.Y<surfaceY && loaded) undergroundCargo=true;
                        if(w.NextCell.HasValue && Math.Abs(w.Cell.X-entranceX)<=3)
                        {
                            if(w.NextCell.Value.Y<w.Cell.Y) downwardFrames++;
                            if(w.NextCell.Value.Y>w.Cell.Y && loaded) loadedUpwardFrames++;
                        }
                    }
                    if(follow!=null)
                    {
                        var worker=workers.First(w=>w.Id==follow);
                        if(items.Any(item=>worker.Bag.Count(item)>0)) loadedFrames++;
                        // Keep the tunnel exit in view until the carrier reaches the surface.
                        camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(entranceX-4,surfaceY-1,-10));
                        filmStockIncrease=Math.Max(filmStockIncrease,items.Sum(Stock)-stockAtStart);
                    }
                    camera.Render();
                    var active=RenderTexture.active; RenderTexture.active=scene;
                    try { pixels.ReadPixels(new Rect(0,0,640,360),0,0,false); }
                    finally { RenderTexture.active=active; }
                    double stamp=Time.realtimeSinceStartupAsDouble;
                    frames.Add(pixels.GetRawTextureData<byte>().ToArray()); stamps.Add(stamp);
                    trace.Add($"{frames.Count-1}\t{stamp.ToString("R",CultureInfo.InvariantCulture)}\t{label}\t{items.Sum(Stock)}\t"+
                        string.Join(";",workers.Select(w=>$"{w.Id}:{w.Stage}:{w.Cell}:next={w.NextCell}:fraction={w.TravelFraction:F3}:bag={w.Bag.CountedTotal}")));
                    movementCounts.Add((downwardFrames-downBefore,loadedUpwardFrames-upBefore));
                    Conserve();
                    if(label=="ledge-approach" && workers.Any(w=>w.Stage==ConstructionWorkerStage.Harvesting && w.Cell==second)) yield break;
                    if(label=="underground-mining" && workers.Any(w=>w.Cell.Y<surfaceY && items.Any(item=>w.Bag.Count(item)>0))) yield break;
                    yield return null;
                }
            }
            try
            {
                host.SetSimulationSpeed(0); camera.targetTexture=uiTarget;
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(entranceX-1,surfaceY-1,-10));
                camera.orthographicSize=6;
                foreach(var frame in InputFrames()) yield return frame;
                Snapshot("initial");
                foreach(var step in Open(first)) yield return step;
                if(!naturalLedges) Stairs(entrance,first,"qa-underground-first");
                foreach(var step in Open(corridor)) yield return step;
                foreach(var step in Open(second)) yield return step;
                if(!naturalLedges) Stairs(first,second,"qa-underground-second");
                foreach(var step in Designate(ore)) yield return step;
                phase="ore-arrival";
                double arrivalDeadline=Math.Min(deadline,Time.realtimeSinceStartupAsDouble+25);
                if(naturalLedges)
                {
                    scene=new RenderTexture(640,360,24) {filterMode=FilterMode.Point}; scene.Create();
                    pixels=new Texture2D(640,360,TextureFormat.RGB24,false);
                    camera.targetTexture=scene; host.SetSimulationSpeed(1);
                    foreach(var step in Film(625,"ledge-approach")) yield return step;
                }
                else host.SetSimulationSpeed(4);
                while(!host.World.Construction.Workforce.WorkerSnapshots.Any(w=>w.Stage==ConstructionWorkerStage.Harvesting && w.Cell==second))
                {
                    Deadline();
                    if(Time.realtimeSinceStartupAsDouble>arrivalDeadline) throw new TimeoutException("No resident started underground ore work within 25 seconds.");
                    yield return null;
                }
                host.SetSimulationSpeed(0); Snapshot("before-mid-restore");
                var source=host.World;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(GridWorldPersistence.Capture(source),source,out var next,out var restoreFailure),Is.True,restoreFailure);
                host.ReplaceWorld(next,host.Coordinates); Conserve();
                foreach(var frame in InputFrames()) yield return frame;
                Snapshot("after-mid-restore");
                if(scene==null)
                {
                    scene=new RenderTexture(640,360,24) {filterMode=FilterMode.Point}; scene.Create();
                    pixels=new Texture2D(640,360,TextureFormat.RGB24,false);
                }
                int miningStart=frames.Count;
                camera.targetTexture=scene; host.SetSimulationSpeed(1);
                foreach(var step in Film(naturalLedges ? 100 : 150,"underground-mining")) yield return step;
                int miningFrames=frames.Count-miningStart;
                int exitStart=frames.Count;
                host.SetSimulationSpeed(4); phase="underground-pickup";
                string carrier=null;
                double pickupDeadline=Math.Min(deadline,Time.realtimeSinceStartupAsDouble+15);
                while(carrier==null)
                {
                    Deadline();
                    carrier=host.World.Construction.Workforce.WorkerSnapshots.Where(w=>w.Cell.Y<surfaceY && items.Any(i=>w.Bag.Count(i)>0)).Select(w=>w.Id).FirstOrDefault();
                    if(carrier!=null) { undergroundCargo=true; break; }
                    if(Time.realtimeSinceStartupAsDouble>pickupDeadline) throw new TimeoutException("No actual underground cargo pickup within 15 seconds.");
                    yield return null;
                }
                host.SetSimulationSpeed(1); camera.orthographicSize=5;
                foreach(var step in Film(200,"underground-cargo-exit",carrier)) yield return step;
                Assert.That(undergroundCargo,Is.True); Assert.That(loadedFrames,Is.GreaterThan(25));
                if(naturalLedges)
                {
                    Assert.That(downwardFrames,Is.GreaterThan(0),"Film must show actual NextCell descent over a natural ledge.");
                    Assert.That(loadedUpwardFrames,Is.GreaterThan(0),"Film must show actual loaded NextCell ascent to the surface.");
                }
                host.SetSimulationSpeed(4); phase="delivery";
                while(targets.Any(c=>host.World.Construction.Ground.TryReadNode(c,out _)) || items.Any(i=>Stock(i)<initialStock[i]+outputs[i]))
                { Deadline(); Conserve(); yield return null; }
                host.SetSimulationSpeed(0); Conserve();
                foreach(var cell in targets) Assert.That(host.World.Grid.TryGetCell(cell,out var terrain) && terrain.Area==CellArea.Interior,Is.True);
                var delivered=items.ToDictionary(i=>i,Stock);
                source=host.World;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(GridWorldPersistence.Capture(source),source,out next,out restoreFailure),Is.True,restoreFailure);
                host.ReplaceWorld(next,host.Coordinates); Conserve();
                foreach(var item in items) Assert.That(Stock(item),Is.EqualTo(delivered[item]));
                camera.targetTexture=uiTarget; camera.orthographicSize=7;
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(entranceX-3,surfaceY-1,-10));
                foreach(var frame in InputFrames()) yield return frame;
                Snapshot("delivered");
                File.WriteAllText(EvidencePath("underground-excavation.txt"),
                    (naturalLedges ? "PASS actual UI excavation with automatic natural ledges and no QA traversal links; " : "PASS actual UI excavation with normal public stair links; ")+
                    "resident underground movement/mining/cargo exit/storage delivery; mid-work and completed restore; conserved output quantities.\n"+
                    (naturalLedges ? "Controlled input: paused mouse designation, camera and 1x/4x speed. No actor teleport, QA stair links or needs freeze.\n" : "Controlled input: paused mouse designation, normal traversal-link commands, camera and 1x/4x speed. No actor teleport or needs freeze.\n")+
                    string.Join(";",items.Select(i=>$"{i}: stock {initialStock[i]}->{Stock(i)}, excavated output={outputs[i]}"))+"\n"+
                    $"Frames={frames.Count} at requested25fps; miningFrames={miningFrames}; miningFPS={(miningFrames>1 ? (miningFrames-1)/(stamps[miningStart+miningFrames-1]-stamps[miningStart]) : 0):F2}; exitFPS={199/(stamps[^1]-stamps[exitStart]):F2}; loadedFrames={loadedFrames}; filmed storage increase={filmStockIncrease}; downward NextCell frames={downwardFrames}; loaded upward NextCell frames={loadedUpwardFrames}.\n");
                passed=true;
            }
            finally
            {
                host.SetSimulationSpeed(0);
                try
                {
                    try
                    {
                        if(!passed)
                        {
                            File.WriteAllText(EvidencePath("underground-failure.txt"),$"FAIL phase={phase}; frames={frames.Count}; undergroundCargo={undergroundCargo}; loadedFrames={loadedFrames}; naturalLedges={naturalLedges}; downwardFrames={downwardFrames}; loadedUpwardFrames={loadedUpwardFrames}.\n");
                            Snapshot("failed");
                        }
                    }
                    finally
                    {
                        string folder=EvidencePath("underground-frames"); Directory.CreateDirectory(folder);
                        if(pixels!=null) for(int i=0;i<frames.Count;i++)
                        { pixels.LoadRawTextureData(frames[i]); File.WriteAllBytes(Path.Combine(folder,i.ToString("D3")+".png"),pixels.EncodeToPNG()); }
                        File.WriteAllLines(Path.Combine(folder,"timestamps.txt"),stamps.Select(t=>t.ToString("R",CultureInfo.InvariantCulture)));
                        File.WriteAllText(EvidencePath("underground-trace.tsv"),"frame\tseconds\tphase\tstorage\tworkers\n"+string.Join("\n",trace.Select((line,index)=>index+line.Substring(line.IndexOf('\t')))));
                    }
                }
                finally
                {
                    camera.targetTexture=previous;
                    if(scene!=null) {scene.Release(); UnityEngine.Object.DestroyImmediate(scene);}
                    if(pixels!=null) UnityEngine.Object.DestroyImmediate(pixels);
                    InputSystem.RemoveDevice(mouse);
                    InputSystem.settings.backgroundBehavior=background;
                    InputSystem.settings.editorInputBehaviorInPlayMode=editorInput;
                }
            }
        }
    }
}
