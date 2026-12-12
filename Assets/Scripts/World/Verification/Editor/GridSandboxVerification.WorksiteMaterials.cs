using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureWorksiteMaterials(GridWorld world,Camera camera,Action<string> capture,string[] people)
        {
            host.SetSimulationSpeed(0);
            var saved=GridWorldPersistence.Capture(world);
            saved.calendar.elapsedSeconds=100;
            saved.weather=SavedWeatherProfile.Capture(new WeatherDefinition(73,1440,1440,1440,1,0,1,1));
            foreach(var person in saved.residents.actors)foreach(var need in person.needs)need.value=.95;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out world,out var reason),Is.True,reason);
            host.ReplaceWorld(world,host.Coordinates);host.SetEnvironmentInputs(new EnvironmentStepInputs(20,80));
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CHARACTER_MOTION")=="1")
            {
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var isolated,out reason),Is.True,reason);
                DungeonStory.World.Presentation.CharacterAppearanceVisualVerification.VerifyMotion(isolated,people[0],EvidencePath("motion-contracts.txt"));
                if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CHARACTER_MOTION_CONTRACTS_ONLY")=="1")yield break;
            }
            // Isolate this delivery from the demo's pre-existing food/medicine replenishment queue.
            foreach(var facility in saved.industry.facilities)
                foreach(var target in facility.stockTargets ?? Array.Empty<SavedFacilityStack>())
                    Assert.That(world.Facilities.TryRequestStock(facility.id,target.item,0),Is.True);
            foreach(string id in people)
            {
                Assert.That(world.CharacterOrderCommands.TrySetDrafted(id,true,out reason),Is.True,reason);
                Assert.That(world.Residents.TrySetSchedule(id,0,24,ResidentScheduleSlot.Work),Is.True);
                foreach(var kind in ResidentWorkKinds.Supported)
                    Assert.That(world.Residents.TrySetWorkPriority(id,kind,kind==ResidentWorkKinds.Production||kind==ResidentWorkKinds.Hauling||kind==ResidentWorkKinds.Construction?1:0),Is.True);
            }
            for(int i=2;i<people.Length;i++)
                Assert.That(world.CharacterOrderCommands.TryIssue(people[i],new OrderTarget("tactics",i+":9","move"),out reason),Is.True,reason);
            const string bench="workpiece-bench",table="workpiece-table",product="quest:table-vase",site="workpiece-construction";
            foreach(string emptyBed in new[]{"demo-bed-4","demo-bed-5","demo-bed-6"})
                Assert.That(world.TryRemove(emptyBed,out _,out var removal),Is.True,removal.ToString());
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SHARED_COOKING") == "1")
            {
                var cooking = CaptureCookingResumption(world, camera, capture, people);
                try { while (cooking.MoveNext()) yield return cooking.Current; }
                finally { (cooking as IDisposable)?.Dispose(); }
                yield break;
            }
            Assert.That(world.Facilities.TryPlaceForSetup(bench,"quest:furnishing-bench",new CellCoord(10,9),0,out reason),Is.True,reason);
            Assert.That(world.Facilities.TryPlaceForSetup(table,"quest:dining-table",new CellCoord(16,9),0,out reason),Is.True,reason);
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORKPIECE_QUEUE")=="1")
            {
                var film=CaptureStoredWorkpieces(world,camera,capture,people,bench);
                try { while(film.MoveNext())yield return film.Current; }
                finally { (film as IDisposable)?.Dispose(); }
                yield break;
            }
            Assert.That(world.Facilities.TryDepositItem(bench,"stone",1),Is.True);
            Assert.That(world.Facilities.TryQueueProduction(bench,"table-vase",1),Is.True);
            string first=people[0],second=people[1];
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(first,false,out reason),Is.True,reason);
            Assert.That(world.CharacterOrderCommands.TryIssue(first,new OrderTarget("production",bench),out reason),Is.True,reason);
            camera.orthographicSize=2.7f;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(10.5f,10.3f,-10));
            string folder=EvidencePath("worksite-frames");Directory.CreateDirectory(folder);
            using var trace=new StreamWriter(EvidencePath("worksite.tsv")){AutoFlush=true};
            using var report=new StreamWriter(EvidencePath("worksite.txt")){AutoFlush=true};
            trace.WriteLine("frame\trealtime\tphase\tprogress\tstock\tbag\tdelivered\twork\tworkerStage\tactivity\taction\ttarget");
            report.WriteLine("Recording setup: actual Demo world and six residents; calm daytime/needs .95; four drafted bystanders move away by normal tactical commands; existing food/medicine restock targets set to zero for recording; three empty beds removed by normal command to arrange a clear workshop bay; authored workbench/table placements and a nearby material stockpile. All progress, construction, pickup and delivery use normal game commands/ticks. No completion or bag writes.");
            host.SetSimulationSpeed(1);
            double start=Time.realtimeSinceStartupAsDouble,changed=start,retained=0;
            int phase=0,frame=0;bool carried=false,delivered=false,working=false,restoredSite=false;
            int initialWood=0,initialStone=0;
            bool assembly=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORKSITE_ASSEMBLY")=="1";
            bool quarter=false,half=false,full=false,restoredAssembly=false;
            for(;frame<1800;frame++)
            {
                while(Time.realtimeSinceStartupAsDouble<start+frame*.05)yield return null;
                double now=Time.realtimeSinceStartupAsDouble;
                Assert.That(now-start,Is.LessThan(150),"Worksite sequence stalled");
                bool hasStation=world.Facilities.TryGetSnapshot(bench,out var station);
                Assert.That(hasStation || phase==7,Is.True,"The workshop exists until the final size comparison replaces it.");
                world.Construction.Workforce.TryReadWorker(second,out var worker);
                int bag=worker.Bag.Count(product),ready=station.Inventory.Count(product);
                if(phase==0 && station.Progress>=.34)
                {
                    retained=station.Progress;
                    Assert.That(world.CharacterOrderCommands.TrySetDrafted(first,true,out reason),Is.True,reason);
                    capture(EvidencePath("01-interrupted.png"));
                    var checkpoint=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
                    Assert.That(checkpoint.industry.facilities.Single(f=>f.id==bench).production.worker,Is.Null.Or.Empty);
                    Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint,world,out world,out reason),Is.True,reason);
                    host.ReplaceWorld(world,host.Coordinates);
                    Assert.That(world.CharacterOrderCommands.TryIssue(first,new OrderTarget("tactics","7:9","move"),out reason),Is.True,reason);
                    phase=1;changed=now;report.WriteLine($"PASS interrupted and JSON restored at progress {retained:F4}; batch held without operator.");
                }
                else if(phase==1)
                {
                    Assert.That(station.Progress,Is.EqualTo(retained).Within(.00001));
                    if(now-changed>3)
                    {
                        Assert.That(world.CharacterOrderCommands.TrySetDrafted(second,false,out reason),Is.True,reason);
                        Assert.That(world.CharacterOrderCommands.TryIssue(second,new OrderTarget("production",bench),out reason),Is.True,reason);
                        phase=2;changed=now;
                    }
                }
                else if(phase==2 && ready==1)
                {
                    Assert.That(world.CharacterOrderCommands.TrySetDrafted(second,true,out reason),Is.True,reason);
                    capture(EvidencePath("02-finished.png"));
                    phase=3;changed=now;
                    Assert.That(world.Residents.GetRecentActivity(second).Count(e=>e.KindId=="journal:facility-use"&&e.Description.Contains(bench+" / "+product)),Is.EqualTo(1));
                    report.WriteLine("PASS replacement worker finished one real vase; one completion journal entry.");
                }
                else if(phase==3 && now-changed>2)
                {
                    Assert.That(world.Facilities.TryRequestAttachment(table,"vase",product,out reason),Is.True,reason);
                    Assert.That(world.CharacterOrderCommands.TrySetDrafted(second,false,out reason),Is.True,reason);
                    phase=4;changed=now;
                    camera.orthographicSize=3.2f;
                    camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(13,10.4f,-10));
                }
                else if(phase==4)
                {
                    if(bag>0)
                    {
                        Assert.That(ready,Is.Zero,"Picked-up product cannot remain on the station");
                        if(!carried)capture(EvidencePath("03-carried.png"));carried=true;
                    }
                    if(world.Facilities.ReadAttachments(table).Any(a=>a.SlotId=="vase"&&a.AppliedItem==product))
                    {
                        Assert.That(carried,Is.True);Assert.That(bag,Is.Zero);
                        capture(EvidencePath("04-delivered.png"));
                        report.WriteLine("PASS actual vase bench→resident bag→table attachment; no duplicate station/bag product.");
                        Assert.That(world.Construction.TryAddSupply("worksite-supply",new CellCoord(12,9),16,out reason),Is.True,reason);
                        Assert.That(world.Construction.TryDepositSupply("worksite-supply","wood",4),Is.True);
                        Assert.That(world.Construction.TryDepositSupply("worksite-supply","stone",3),Is.True);
                        initialWood=Count("wood");initialStone=Count("stone");
                        Assert.That(world.Construction.TryStart(site,"blacksmith-workbench",new CellCoord(13,9),0,out reason),Is.True,reason);
                        phase=5;changed=now;
                    }
                }
                var building=world.Construction.SiteSnapshots.FirstOrDefault(s=>s.Id==site);
                if(phase==5)
                {
                    if(assembly && building.WorkRequired>0)
                    {
                        double fraction=building.WorkDone/building.WorkRequired;
                        if(!quarter && fraction>=.25){capture(EvidencePath("07-quarter.png"));quarter=true;}
                        if(!half && fraction>=.55){capture(EvidencePath("08-half.png"));half=true;}
                        if(!full && fraction>=.92){capture(EvidencePath("09-assembled.png"));full=true;}
                        if(!restoredAssembly && fraction>=.45)
                        {
                            double progress=building.WorkDone;
                            var checkpoint=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
                            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint,world,out world,out reason),Is.True,reason);
                            Assert.That(world.Construction.SiteSnapshots.Single(s=>s.Id==site).WorkDone,Is.EqualTo(progress));
                            host.ReplaceWorld(world,host.Coordinates);restoredAssembly=true;
                            report.WriteLine("PASS actual mid-construction JSON reload at "+fraction.ToString("F3")+"; display derives from retained WorkDone.");
                        }
                    }
                    if(building.Delivered.Total>0)
                    {
                        if(!delivered)capture(EvidencePath("05-materials.png"));delivered=true;
                        if(!restoredSite)
                        {
                            var checkpoint=GridWorldPersistence.Capture(world);
                            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint,world,out var copy,out reason),Is.True,reason);
                            var actual=copy.Construction.SiteSnapshots.Single(s=>s.Id==site);
                            Assert.That(actual.Delivered.Total,Is.EqualTo(building.Delivered.Total));
                            Assert.That(actual.WorkDone,Is.EqualTo(building.WorkDone));restoredSite=true;
                        }
                    }
                    working|=building.WorkDone>0;
                    if(world.Facilities.TryGetSnapshot(site,out _))
                    {
                        if(assembly)Assert.That(quarter&&half&&full&&restoredAssembly,Is.True);
                        Assert.That(delivered&&working&&restoredSite,Is.True,"Real delivered materials and work required");
                        Assert.That(Count("wood"),Is.EqualTo(initialWood-4));Assert.That(Count("stone"),Is.EqualTo(initialStone-3));
                        phase=6;changed=now;report.WriteLine("PASS real construction delivers/consumes 4 wood + 3 stone, checkpoint retains delivered stock/progress; completed site leaves no material pile.");
                    }
                }
                capture(Path.Combine(folder,frame.ToString("D4")+".png"));
                world.Residents.TryRead(second,out var actorState);
                trace.WriteLine($"{frame}\t{now:R}\t{phase}\t{station.Progress:R}\t{ready}\t{bag}\t{building.Delivered.Total}\t{building.WorkDone:R}\t{worker.Stage}\t{actorState.ActivityId}\t{actorState.Action}\t{actorState.TargetId}");
                if(frame%200==0)File.WriteAllText(EvidencePath("worksite-state.json"),JsonUtility.ToJson(GridWorldPersistence.Capture(world),true));
                if(phase==6 && now-changed>2)
                {
                    capture(EvidencePath("06-built.png"));
                    if(!assembly)break;
                    Assert.That(world.CharacterOrderCommands.TrySetDrafted(second,true,out reason),Is.True,reason);
                    Assert.That(world.TryRemove("demo-bed-3",out _,out var removedBed),Is.True,removedBed.ToString());
                    Assert.That(world.TryRemove(bench,out _,out removedBed),Is.True,removedBed.ToString());
                    Assert.That(world.Construction.TryStart("wide-frame","bed",new CellCoord(7,9),0,out reason),Is.True,reason);
                    Assert.That(world.Construction.TryStart("narrow-frame","medicine-cabinet",new CellCoord(11,9),0,out reason),Is.True,reason);
                    Assert.That(world.CharacterOrderCommands.TryIssue(first,new OrderTarget("tactics","4:9","move"),out reason),Is.True,reason);
                    camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(10.2f,10.7f,-10));
                    camera.orthographicSize=3.2f;phase=7;changed=now;
                }
                if(phase==7 && now-changed>5)
                {
                    capture(EvidencePath("10-frame-sizes.png"));
                    report.WriteLine("PASS actual bed and medicine-cabinet construction sites displayed beside completed workbench; no display-only facility instances.");
                    break;
                }
                yield return null;
            }
            Assert.That(phase,Is.EqualTo(assembly?7:6),"Sequence must reach actual construction completion");
            host.SetSimulationSpeed(0);report.WriteLine($"PASS capture {frame+1} frames; real timestamps in worksite.tsv.");
            int Count(string item)
            {
                int total=world.Facilities.Snapshots.Sum(f=>f.Inventory.Count(item))+
                    world.Construction.SupplySnapshots.Where(s=>s.IsStockpile).Sum(s=>s.Inventory.Count(item))+
                    world.Construction.SiteSnapshots.Sum(s=>s.Delivered.Count(item));
                foreach(string id in people)if(world.Construction.Workforce.TryReadWorker(id,out var person))total+=person.Bag.Count(item);
                return total;
            }
        }
        private static IEnumerator CaptureCookingResumption(GridWorld world, Camera camera, Action<string> capture, string[] people)
        {
            const string kitchen = "resumed-kitchen", menu = "buffet-stew";
            string cook = people[0];
            Assert.That(world.Facilities.TryPlaceForSetup(kitchen, "buffet-counter", new CellCoord(10,9), 0, out var reason), Is.True, reason);
            Assert.That(world.Shops.TrySetBuffetPlan(kitchen, menu, 0, 1), Is.True);
            Assert.That(world.Facilities.TryDepositItem(kitchen, "survival:preserved_food", 1), Is.True);
            Assert.That(world.Facilities.TryDepositItem(kitchen, "drinking-water", 1), Is.True);
            foreach (var item in new[] { "survival:preserved_food", "drinking-water" })
                Assert.That(world.Facilities.TryRequestStock(kitchen, item, 0), Is.True);
            Assert.That(world.Construction.TryAddSupply("cooking-return-store", new CellCoord(13,9), 8, out reason), Is.True, reason);
            Assert.That(world.Residents.TrySetWorkPriority(cook, ResidentWorkKinds.Cooking, 1), Is.True);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(cook, false, out reason), Is.True, reason);
            camera.orthographicSize = 2.7f;
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(10.5f,10.3f,-10));
            string folder = EvidencePath("cooking-frames"); Directory.CreateDirectory(folder);
            using var trace = new StreamWriter(EvidencePath("cooking.tsv")) { AutoFlush = true };
            trace.WriteLine("frame\trealtime\tphase\tprogress\tx\twood\tdisplayX\tdisplayY\tgameTime");
            bool motionCapture=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CHARACTER_MOTION")=="1";
            bool particleCapture=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LIVING_PARTICLES")=="1";
            int peakSteam=0;
            double frameSeconds=motionCapture?1.0/30:.05;
            var figures=host.GetComponentInChildren<DungeonStory.World.Presentation.GridFacilityView>();
            host.SetSimulationSpeed(1);
            double start = Time.realtimeSinceStartupAsDouble, changed = start, retained = 0;
            int phase = 0; bool returned = false;
            for (int frame = 0; frame < (motionCapture?2400:1200); frame++)
            {
                while (Time.realtimeSinceStartupAsDouble < start + frame * frameSeconds) yield return null;
                double now = Time.realtimeSinceStartupAsDouble;
                world.Construction.Workforce.TryReadWorker(cook, out var worker);
                var row = GridWorldPersistence.CaptureForSceneReload(world).shops.kitchens.Single(k => k.kitchen == kitchen);
                Assert.That(world.Facilities.TryGetSnapshot(kitchen, out var station), Is.True);
                if (phase == 0 && row.batchSeconds > .05)
                {
                    retained = row.batchSeconds; host.SetSimulationSpeed(0);
                    capture(EvidencePath("cooking-01-started.png")); phase = 1; changed = now;
                }
                else if (phase == 1 && now - changed > 1)
                {
                    Assert.That(world.Construction.Ground.TryDrop(new CellCoord(6,9), "wood", 3), Is.True);
                    Assert.That(world.Residents.TrySetWorkPriority(cook, ResidentWorkKinds.Cooking, 2), Is.True);
                    host.SetSimulationSpeed(1); phase = 2;
                }
                else if (phase == 2 && worker.Bag.Count("wood") > 0)
                {
                    host.SetSimulationSpeed(0); retained = row.batchSeconds;
                    Assert.That(row.servingReserved, Is.True);
                    Assert.That(row.cook, Is.Null.Or.Empty);
                    capture(EvidencePath("cooking-02-other-work.png"));
                    var checkpoint = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
                    Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint, world, out world, out reason), Is.True, reason);
                    host.ReplaceWorld(world, host.Coordinates);
                    Assert.That(GridWorldPersistence.CaptureForSceneReload(world).shops.kitchens.Single(k => k.kitchen == kitchen).batchSeconds, Is.EqualTo(retained).Within(1e-6));
                    Assert.That(world.Residents.TrySetWorkPriority(cook, ResidentWorkKinds.Cooking, 1), Is.True);
                    phase = 3; changed = now;
                }
                else if (phase == 3 && now - changed > 1) { host.SetSimulationSpeed(1); phase = 4; }
                else if (phase == 4 && row.batchSeconds > retained)
                {
                    Assert.That(worker.Bag.Count("wood"), Is.Zero);
                    returned = true; capture(EvidencePath("cooking-03-resumed.png")); phase = 5;
                }
                if ((phase == 4 || phase == 5) && station.Inventory.Count("stew") == 1)
                {
                    Assert.That(returned, Is.True);
                    Assert.That(station.Inventory.Count("survival:preserved_food"), Is.Zero);
                    Assert.That(station.Inventory.Count("drinking-water"), Is.Zero);
                    Assert.That(world.Construction.SupplySnapshots.Single(s => s.Id == "cooking-return-store").Inventory.Count("wood"), Is.EqualTo(3));
                    Assert.That(world.Residents.GetRecentActivity(cook).Count(e => e.KindId == "journal:facility-use" && e.Description.Contains("주방 / stew")), Is.EqualTo(1));
                    host.SetSimulationSpeed(particleCapture?1:0); capture(EvidencePath("cooking-04-finished.png"));
                    phase = 6; changed = now;
                    File.WriteAllText(EvidencePath("cooking.txt"), "PASS actual Demo buffet cooking -> higher priority hauling -> JSON restore with retained ingredients/progress -> same cook resumes -> exactly one serving and journal. One food + one water consumed, wood3 delivered. All stages use normal AI and public commands; setup sets needs/daytime and places stocked station.\n");
                }
                var displayed=figures.GetDisplayedWorkerPosition(worker,0);
                if(particleCapture)
                {
                    var steam=host.GetComponentsInChildren<ParticleSystem>().Single(p=>p.name=="Cooking steam");
                    peakSteam=Math.Max(peakSteam,steam.particleCount);
                    if(phase==6 && now-changed>2)
                    {
                        Assert.That(peakSteam,Is.GreaterThan(0),"Actual cooking must emit native particles.");
                        Assert.That(steam.particleCount,Is.Zero,"Completed cooking must stop emitting and let existing steam expire.");
                        File.WriteAllText(EvidencePath("cooking-particles.txt"),$"PASS native steam peak={peakSteam}; completion emission stopped and expired; shared pool count="+host.GetComponentsInChildren<ParticleSystem>().Count(p=>p.transform.parent.name=="Living pixel particles"));
                    }
                }
                trace.WriteLine($"{frame}\t{now-start:F4}\t{phase}\t{row.batchSeconds:F6}\t{worker.Cell.X}\t{worker.Bag.Count("wood")}\t{displayed.x:F6}\t{displayed.y:F6}\t{world.Facilities.SimulatedSeconds:F6}");
                if(!motionCapture || phase>0)capture(Path.Combine(folder, frame.ToString("D4") + ".png"));
                if (phase == 6 && now - changed > 2) break;
                yield return null;
            }
            Assert.That(phase, Is.EqualTo(6), "Cooking must resume after completing the replacement delivery.");
            host.SetSimulationSpeed(0);
        }

        private static IEnumerator CaptureStoredWorkpieces(GridWorld world,Camera camera,Action<string> capture,string[] people,string bench)
        {
            Assert.That(world.Facilities.TryDepositItem(bench,"stone",1),Is.True);
            Assert.That(world.Facilities.TryDepositItem(bench,"wood",2),Is.True);
            Assert.That(world.Facilities.TryQueueProduction(bench,"table-vase",1),Is.True);
            Assert.That(world.Facilities.TryQueueProduction(bench,"red-cloth",1),Is.True);
            var queue=world.Facilities.ReadProductionQueue(bench);
            long vase=queue[0].OrderId,cloth=queue[1].OrderId;
            Assert.That(world.Facilities.TrySetProductionWorker(bench,vase,people[0]),Is.True);
            Assert.That(world.Facilities.TrySetProductionWorker(bench,cloth,people[1]),Is.True);
            Assert.That(world.CharacterOrderCommands.TryIssue(people[1],new OrderTarget("tactics","11:9","move"),out var reason),Is.True,reason);
            host.SetSimulationSpeed(1);
            double wait=Time.realtimeSinceStartupAsDouble;
            while(!world.Construction.Workforce.TryReadWorker(people[1],out var nearby) || nearby.Cell!=new CellCoord(11,9))
            { Assert.That(Time.realtimeSinceStartupAsDouble-wait,Is.LessThan(25));yield return null; }
            host.SetSimulationSpeed(0);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(people[0],false,out reason),Is.True,reason);
            Assert.That(world.CharacterOrderCommands.TryIssue(people[0],new OrderTarget("production",bench),out reason),Is.True,reason);
            camera.orthographicSize=2.7f;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(10.5f,10.3f,-10));
            var background=InputSystem.settings.backgroundBehavior;
            var editorInput=InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode=InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var mouse=InputSystem.AddDevice<Mouse>("WorkpieceQueueQA");
            try
            {
                var point=camera.WorldToScreenPoint(host.Coordinates.GetCellCenterWorld(new CellCoord(10,9)));
                MouseAt(new Vector2(point.x,point.y),true);
                for(int i=0;i<6;i++)yield return null;
                MouseAt(new Vector2(point.x,point.y),false);
                for(int i=0;i<12;i++)yield return null;
                var ui=host.GetComponent<UIDocument>().rootVisualElement;
                Assert.That(ui.Q<Label>("production-drag:"+cloth),Is.Not.Null,"Actual map click opens drag rows.");
                capture(EvidencePath("00-queue-ui.png"));
                string folder=EvidencePath("queue-frames");Directory.CreateDirectory(folder);
                using var trace=new StreamWriter(EvidencePath("queue.tsv")){AutoFlush=true};
                trace.WriteLine("frame\trealtime\tphase\tprogress\tworkerX\twoodBag");
                host.SetSimulationSpeed(1);
                double start=Time.realtimeSinceStartupAsDouble,changed=start;int phase=0,frame=0;
                Vector2 dragFrom=default,dragTo=default;Label dragHandle=null;double retained=0;bool carriedWood=false,leftBench=false,resumed=false;
                for(;frame<1000;frame++)
                {
                    while(Time.realtimeSinceStartupAsDouble<start+frame*.05)yield return null;
                    double now=Time.realtimeSinceStartupAsDouble;
                    Assert.That(world.Facilities.TryGetSnapshot(bench,out var station),Is.True);
                    Assert.That(world.Facilities.TryReadProduction(bench,out var active),Is.True);
                    if(phase==0 && station.Progress>=.1)
                    {
                        host.SetSimulationSpeed(0);
                        var handle=ui.Q<Label>("production-drag:"+cloth);dragHandle=handle;
                        var target=ui.Q<VisualElement>("production-order:"+vase);
                        dragFrom=handle.worldBound.center;
                        dragTo=new Vector2(handle.worldBound.center.x,target.worldBound.yMin+2);
                        SendDrag(EventType.MouseDown,dragFrom);phase=1;changed=now;
                    }
                    else if(phase==1)
                    {
                        float amount=(float)(now-changed);
                        SendDrag(EventType.MouseDrag,Vector2.Lerp(dragFrom,dragTo,Mathf.Clamp01(amount)));
                        if(amount>1.1f){SendDrag(EventType.MouseUp,dragTo);phase=2;changed=now;}
                    }
                    else if(phase==2 && now-changed>.5)
                    {
                        Assert.That(world.Facilities.ReadProductionQueue(bench)[0].RecipeKey,Is.EqualTo("red-cloth"),"Real pointer drag changes priority.");
                        Assert.That(active.RecipeKey,Is.EqualTo("table-vase"),"Drafted designated worker must not block incumbent.");
                        capture(EvidencePath("01-dragged-priority.png"));
                        Assert.That(world.CharacterOrderCommands.TrySetDrafted(people[1],false,out reason),Is.True,reason);
                        host.SetSimulationSpeed(1);phase=3;changed=now;
                    }
                    else if(phase==3 && active.RecipeKey=="red-cloth" && station.Progress>0)
                    {
                        var stored=world.Facilities.ReadProductionQueue(bench).Single(e=>e.RecipeKey=="table-vase");
                        Assert.That(stored.InProgress,Is.GreaterThan(0));retained=stored.StoredProgress;
                        Assert.That(retained,Is.GreaterThanOrEqualTo(.1));
                        host.SetSimulationSpeed(0);phase=4;changed=now;
                        capture(EvidencePath("02-worker-yield.png"));
                        Assert.That(world.Construction.Ground.TryDrop(new CellCoord(6,9),"wood",3),Is.True);
                        Assert.That(world.Construction.TryAddSupply("return-store",new CellCoord(13,9),8,out reason),Is.True,reason);
                    }
                    else if(phase==4 && now-changed>1.5)
                    {
                        var close=ui.Q<Button>("facility-close");
                        using(var submit=NavigationSubmitEvent.GetPooled()){submit.target=close;close.SendEvent(submit);}
                        host.SetSimulationSpeed(1);phase=5;changed=now;
                    }
                    else if(phase==5 && station.Inventory.Count("quest:red-cloth")==1)
                    {host.SetSimulationSpeed(0);phase=6;changed=now;capture(EvidencePath("03-higher-finished.png"));}
                    else if(phase==6 && now-changed>1)
                    {host.SetSimulationSpeed(1);phase=7;changed=now;}
                    else if(phase==7 && station.Inventory.Count("quest:table-vase")==1)
                    {
                        host.SetSimulationSpeed(0);phase=8;changed=now;capture(EvidencePath("04-both-finished.png"));
                        Assert.That(world.Facilities.ReadProductionQueue(bench),Is.Empty);
                        Assert.That(station.Inventory.Count("stone"),Is.Zero);
                        int remainingWood=station.Inventory.Count("wood")+world.Construction.SupplySnapshots.Single(s=>s.Id=="return-store").Inventory.Count("wood");
                        foreach(string id in people)if(world.Construction.Workforce.TryReadWorker(id,out var carrier))remainingWood+=carrier.Bag.Count("wood");
                        Assert.That(remainingWood,Is.EqualTo(3),"Automatic restocking may move the delivered wood onward; total stock is conserved.");
                        Assert.That(carriedWood && leftBench && resumed,Is.True,"Yielded worker must leave, haul, and return before finishing.");
                        Assert.That(world.Residents.GetRecentActivity(people[0]).Count(e=>e.Description.Contains("지시 완료")),Is.EqualTo(1));
                        Assert.That(world.Residents.GetRecentActivity(people[0]).Any(e=>e.Description.Contains("지시 중단")),Is.False);
                        int records=people.Sum(id=>world.Residents.GetRecentActivity(id).Count(e=>e.KindId=="journal:facility-use"&&e.Description.Contains(bench+" / ")));
                        Assert.That(records,Is.EqualTo(2));
                        File.WriteAllText(EvidencePath("queue.txt"),$"PASS actual UI pointer drag; unavailable upper worker skipped; arrival yields and stores vase {retained:P1}; designated coworkers finish cloth then vase; old worker autonomously hauls wood3 from cell6 then resumes vase; stone1/wood2 consumed once; wood3 delivered; completion records2; directive completes once without failure.\n");
                    }
                    world.Construction.Workforce.TryReadWorker(people[0],out var former);
                    if(phase>=4)
                    {
                        if(former.Cell.X<=7)leftBench=true;
                        if(former.Bag.Count("wood")>0 && !carriedWood)
                        {carriedWood=true;capture(EvidencePath("05-other-hauling.png"));}
                        if(carriedWood && active.RecipeKey=="table-vase" && station.Progress>retained && !resumed)
                        {Assert.That(former.Bag.Count("wood"),Is.Zero);resumed=true;capture(EvidencePath("06-returned-work.png"));}
                    }
                    trace.WriteLine($"{frame}\t{now-start:F4}\t{phase}\t{station.Progress:F6}\t{former.Cell.X}\t{former.Bag.Count("wood")}");
                    capture(Path.Combine(folder,frame.ToString("D4")+".png"));
                    if(phase==8 && now-changed>2)break;
                    yield return null;
                }
                Assert.That(phase,Is.EqualTo(8),"Priority and worker yield sequence must finish.");
                host.SetSimulationSpeed(0);
                void SendDrag(EventType type,Vector2 point)
                {
                    var input=new Event{type=type,button=0,mousePosition=point};
                    if(type==EventType.MouseDown){using var e=PointerDownEvent.GetPooled(input);dragHandle.SendEvent(e);}
                    else if(type==EventType.MouseUp){using var e=PointerUpEvent.GetPooled(input);dragHandle.SendEvent(e);}
                    else{using var e=PointerMoveEvent.GetPooled(input);dragHandle.SendEvent(e);}
                }
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);InputSystem.settings.backgroundBehavior=background;
                InputSystem.settings.editorInputBehaviorInPlayMode=editorInput;
            }
            void MouseAt(Vector2 point,bool down)
            {
                var state=new MouseState{position=point};
                if(down)state=state.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left);
                InputSystem.QueueStateEvent(mouse,state);
            }
        }
    }
}
