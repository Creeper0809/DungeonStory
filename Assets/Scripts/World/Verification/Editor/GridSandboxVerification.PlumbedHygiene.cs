using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Construction;
using DungeonStory.World.Cultivation;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CapturePlumbedHygiene()
        {
            const string latrine="plumbing-latrine", tub="plumbing-tub", bin="plumbing-bin", compost="plumbing-compost", planter="plumbing-planter", shower="plumbing-shower";
            var world=host.World; var camera=host.WorldCamera;
            Assert.That(world.Facilities.TryGetSnapshot("demo-dungeon-stone",out var core),Is.True);
            var people=world.Construction.Workforce.WorkerSnapshots.Where(w=>world.Residents.TryRead(w.Id,out _)).Select(w=>w.Id).ToArray();
            Assert.That(people.Length,Is.EqualTo(3)); string actor=people[0];
            int left=core.Cell.X-16, row=core.Cell.Y;
            using var log=new StreamWriter(EvidencePath("plumbed-play.txt")){AutoFlush=true};
            using var trace=new StreamWriter(EvidencePath("plumbed-frames.tsv")){AutoFlush=true};
            log.WriteLine("Actual Demo 3 residents, original terrain/positions/equipment. Controlled nearby facility/input stocks and initial need levels; public service, movement, hauling, production and JSON restore thereafter. No completion/route/cargo outcome assigned.");
            var previous=camera.targetTexture; var size=camera.orthographicSize; var aspect=camera.aspect; var position=camera.transform.position;
            var target=new RenderTexture(1280,720,24); target.Create();
            var pixels=new Texture2D(1280,720,TextureFormat.RGBA32,false);
            byte[] bitmap=new byte[54+1280*720*4];
            using(var writer=new BinaryWriter(new MemoryStream(bitmap))) {
                writer.Write((ushort)0x4d42);writer.Write(bitmap.Length);writer.Write(0);writer.Write(54);writer.Write(40);writer.Write(1280);writer.Write(720);writer.Write((ushort)1);writer.Write((ushort)32);writer.Write(0);writer.Write(1280*720*4);writer.Write(0);writer.Write(0);writer.Write(0);writer.Write(0);
            }
            bool success=false;
            string continuation=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PLUMBED_HYGIENE_CONTINUE");
            IEnumerator wait,clip;
            bool trackingFeces=false; int fecesBeforeComposting=0,additionalFeces=0;var observedToiletEvents=new HashSet<long>();
            string resumedStage=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PLUMBED_HYGIENE_STAGE");
            try {
                host.SetSimulationSpeed(0);camera.aspect=1280f/720;camera.orthographicSize=4;
                if(resumedStage=="compost") {
                    Assert.That(continuation,Is.Not.Null.And.Not.Empty);
                    Reload(JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(continuation)),"continued-compost");
                    // Keep this short production/hauling contract inside an authored work window.
                    // Survival care remains active; an evening leisure schedule is verified separately.
                    foreach (string person in people)
                        Assert.That(world.Residents.TrySetSchedule(person, 0, 24, ResidentScheduleSlot.Work), Is.True);
                    log.WriteLine("FIXTURE public work schedule for the focused compost continuation; needs, reservations and production progress unchanged.");
                    var filmSlot=world.Crops.Definitions.Single(d=>d.FacilityDefinition=="soil-planter").Slots[0].Key;
                    Assert.That(Node(compost).Progress,Is.GreaterThan(.1).And.LessThan(1));
                    BeginFecesAccounting();host.SetSimulationSpeed(2);
                    clip=Clip("05-compost-through-sowing",left+10,90,()=>world.Crops.TryRead(planter,filmSlot,out var p)&&p.GrowingCrop=="sun-grain-compost");
                    while(clip.MoveNext())yield return clip.Current;
                    Assert.That(world.Crops.TryRead(planter,filmSlot,out var filmedPlot)&&filmedPlot.GrowingCrop=="sun-grain-compost",Is.True);
                    clip=Clip("06-sown-tail",left+10,3);while(clip.MoveNext())yield return clip.Current;
                    RoundTrip("final-continuous-world");VerifyFecesAccounting();
                    Assert.That(world.RejectedStockExposureSources,Is.Zero);
                    log.WriteLine("PASS continuous 2x actual resident production, finished compost hauling and sowing; restored final state.");
                    Camera(left+10);Render();File.WriteAllBytes(EvidencePath("compost-continuous-game.png"),pixels.EncodeToPNG());
                    success=true;yield break;
                }
                if(string.IsNullOrEmpty(continuation)) {
                Place(latrine,"toilet",left+4);Place(tub,"wash-tub",left+2);Place(bin,"sealed-waste-bin",left+6);
                Deposit(latrine,"raw-feces",15);Deposit(tub,"drinking-water",1);
                var initial=Checkpoint();
                foreach(var resident in initial.residents.actors) foreach(var need in resident.needs)
                    need.value=resident.id==actor && need.id=="need:excretion"?.1f:.8f;
                Reload(initial,"controlled-start");
                foreach(string person in people) Assert.That(world.Residents.TrySetWorkPriority(person,ResidentWorkKinds.Hauling,1),Is.True);
                host.SetSimulationSpeed(1);
                wait=Wait(()=>Resident(actor).UsingFacility && Resident(actor).TargetId==latrine,"actual latrine use");while(wait.MoveNext())yield return wait.Current;
                clip=Clip("01-primitive-use",left+5,2);while(clip.MoveNext())yield return clip.Current;
                wait=Wait(()=>people.Any(p=>world.Construction.Workforce.TryReadWorker(p,out var worker)&&worker.Bag.Count("raw-feces")>0),"80% actual collection cargo");while(wait.MoveNext())yield return wait.Current;
                int total=TotalFeces(); Assert.That(total,Is.EqualTo(16));RoundTrip("mid-feces-haul");Assert.That(TotalFeces(),Is.EqualTo(total));
                clip=Clip("02-auto-emptying",left+5,12);while(clip.MoveNext())yield return clip.Current;
                wait=Wait(()=>Stock(latrine,"raw-feces")==0 && Stock(bin,"raw-feces")==16,"latrine emptied to sealed bin");while(wait.MoveNext())yield return wait.Current;
                log.WriteLine("PASS actual latrine completion produced one unit at 15/20; 80% pickup, mid-cargo JSON, 16 delivered without loss/duplication.");

                host.SetSimulationSpeed(0);
                var clearance=world.Construction.Ground.NodeSnapshots.Where(n=>!n.ExcavatesTerrain && n.Cell.Y==row &&
                    (n.Cell.X>=left+8 && n.Cell.X<=left+13 || n.Cell.X>=left+18 && n.Cell.X<=left+34)).ToArray();
                foreach(var obstacle in clearance) {
                    Assert.That(world.Construction.Ground.TryOrderHarvest(obstacle.Cell,obstacle.Units),Is.True);
                    log.WriteLine($"FIXTURE public harvest clearance {obstacle.Cell} {obstacle.Item} {obstacle.Units}");
                }
                foreach(string person in people) Assert.That(world.Residents.TrySetWorkPriority(person,ResidentWorkKinds.Harvesting,1),Is.True);
                host.SetSimulationSpeed(4);
                wait=Wait(()=>clearance.All(n=>!world.Construction.Ground.TryReadNode(n.Cell,out _)),"actual residents clear fixture construction sites");while(wait.MoveNext())yield return wait.Current;
                host.SetSimulationSpeed(0);
                foreach(var entry in new[]{(shower,"shower",left+20),("plumbing-basin","washbasin",left+26),("plumbing-flush","flush-toilet",left+32)}) {
                    Place(entry.Item1,entry.Item2,entry.Item3);
                    Place(entry.Item1+"-source","source-tank",entry.Item3-2);
                    Place(entry.Item1+"-in","pipe",entry.Item3-1);
                    Place(entry.Item1+"-out","pipe",entry.Item3+1);
                    Place(entry.Item1+"-sink","tank",entry.Item3+2);
                }
                Assert.That(Supply(shower),Is.Zero);
                Assert.That(world.Facilities.TryFillFluid(shower,"water",20),Is.True);
                Assert.That(world.Facilities.TryFillFluid(shower+"-out","water",8),Is.True);
                Assert.That(world.Facilities.TryFillFluid(shower+"-sink","water",1024),Is.True);
                RoundTrip("empty-supply-blocked-outlet");
                } else {
                    Reload(JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(continuation)),"continued-pipeline");
                    log.WriteLine("CONTINUATION prior actual latrine/haul/clearance evidence remains in its original run: "+continuation);
                    host.SetSimulationSpeed(1);
                }
                if(resumedStage!="shower") {
                Assert.That(Supply(shower),Is.Zero);Assert.That(Node(shower).FluidUnits,Is.EqualTo(20));
                host.SetSimulationSpeed(0);
                Assert.That(world.Facilities.TryFillFluid(shower+"-source","water",10),Is.True);
                host.SetSimulationSpeed(1);
                wait=Wait(()=>Supply(shower)==10,"clean water moves through existing inlet pipe to named reservoir");while(wait.MoveNext())yield return wait.Current;
                Assert.That(Node(shower).FluidUnits,Is.EqualTo(20));
                Assert.That(world.Facilities.TryDrainFluid(shower+"-sink","water",1024),Is.True);
                wait=Wait(()=>Node(shower).FluidUnits<20,"unblocked wastewater leaves through existing outlet pipe");while(wait.MoveNext())yield return wait.Current;
                var destination=Node(shower).Cell;
                Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,true,out var moveReason),Is.True,moveReason);
                Assert.That(world.CharacterOrderCommands.TryIssue(actor,new OrderTarget("tactics",$"{destination.X}:{destination.Y}","move"),out moveReason),Is.True,moveReason);
                wait=Wait(()=>world.Construction.Workforce.TryReadWorker(actor,out var worker)&&worker.Cell==destination,"actual walk to shower area");while(wait.MoveNext())yield return wait.Current;
                Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,false,out moveReason),Is.True,moveReason);
                Assert.That(world.TryApplyCombatHitForSetup(actor,421u,.001,out _),Is.True);
                wait=Wait(()=>Resident(actor).UsingFacility && Resident(actor).TargetId==shower,"foul resident chooses supplied shower");while(wait.MoveNext())yield return wait.Current;
                }
                int cleanBefore=CleanTotal(shower),dirtyBefore=DirtyTotal(shower);double massBefore=WasteMass(shower);
                clip=Clip("03-piped-shower",left+20,8);while(clip.MoveNext())yield return clip.Current;
                RoundTrip("mid-piped-shower");
                wait=Wait(()=>Uses(actor,shower)==1,"restored shower completion");while(wait.MoveNext())yield return wait.Current;
                Assert.That(CleanTotal(shower),Is.EqualTo(cleanBefore-5));Assert.That(DirtyTotal(shower),Is.EqualTo(dirtyBefore+5));
                Assert.That(WasteMass(shower),Is.EqualTo(massBefore+1).Within(1e-6));
                clip=Clip("04-shower-completed",left+20,3);while(clip.MoveNext())yield return clip.Current;
                log.WriteLine("PASS clean water inlet and wastewater outlet use existing transport; empty supply/full drain JSON preserved; unblocking resumes flow; actual 20-second shower/mid-use JSON consumed 5, discharged 5, added pollution1 exactly once.");

                RoundTrip("piped-shower-completed");
                BeginFecesAccounting();
                host.SetSimulationSpeed(0);Place(compost,"compost-bin",left+8);Place(planter,"soil-planter",left+11);Deposit(compost,"wood",1);Deposit(planter,"raw-water",4);
                var slot=world.Crops.Definitions.Single(d=>d.FacilityDefinition=="soil-planter").Slots[0].Key;
                Assert.That(world.Crops.TrySelectCrop(planter,slot,"sun-grain-compost",out var cropReason,repeat:false),Is.True,cropReason);
                foreach(string person in people) {
                    Assert.That(world.Residents.TrySetWorkPriority(person,ResidentWorkKinds.Production,1),Is.True);
                    Assert.That(world.Residents.TrySetWorkPriority(person,ResidentWorkKinds.Cultivation,1),Is.True);
                }
                host.SetSimulationSpeed(1);
                wait=Wait(()=>Node(compost).Progress>.6,"actual stocked compost batch progress");while(wait.MoveNext())yield return wait.Current;
                RoundTrip("mid-compost-batch");
                clip=Clip("05-compost-production",left+10,12);while(clip.MoveNext())yield return clip.Current;
                wait=Wait(()=>world.Crops.TryRead(planter,slot,out var plot)&&plot.GrowingCrop=="sun-grain-compost","actual compost delivered and consumed by sowing");while(wait.MoveNext())yield return wait.Current;
                clip=Clip("06-compost-sowing",left+11,5);while(clip.MoveNext())yield return clip.Current;
                RoundTrip("final-plumbed-world");
                VerifyFecesAccounting();
                Assert.That(world.RejectedStockExposureSources,Is.Zero);
                log.WriteLine("PASS actual raw feces4+wood1->compost2; JSON preserves batch; existing hauling carries fertilizer and sowing consumes1. Three original residents/equipment retained.");
                Camera(left+10);Render();File.WriteAllBytes(EvidencePath("primitive-hygiene-game.png"),pixels.EncodeToPNG());
                Camera(left+26);Render();File.WriteAllBytes(EvidencePath("piped-hygiene-game.png"),pixels.EncodeToPNG());
                success=true;
            }
            finally {
                host.SetSimulationSpeed(0);
                if(!success) {
                    File.WriteAllText(EvidencePath("failed-plumbed-world.json"),JsonUtility.ToJson(Checkpoint()));
                    Render();File.WriteAllBytes(EvidencePath("failed-plumbed.png"),pixels.EncodeToPNG());
                }
                camera.targetTexture=previous;camera.orthographicSize=size;camera.aspect=aspect;camera.transform.position=position;
                target.Release();UnityEngine.Object.Destroy(target);UnityEngine.Object.Destroy(pixels);
            }
            void Place(string id,string definition,int x) {
                Assert.That(world.Facilities.TryPlaceForSetup(id,definition,new CellCoord(x,row),0,out var reason),Is.True,id+": "+reason);
                log.WriteLine($"FIXTURE {id} {definition} {x},{row}");
            }
            void Deposit(string id,string item,int units) { Assert.That(world.Facilities.TryDepositItem(id,item,units),Is.True,id+" "+item);log.WriteLine($"FIXTURE input {id}/{item}={units}"); }
            FacilitySnapshot Node(string id) { Assert.That(world.Facilities.TryGetSnapshot(id,out var node),Is.True,id);return node; }
            ResidentSnapshot Resident(string person) { Assert.That(world.Residents.TryRead(person,out var resident),Is.True,person);return resident; }
            int Stock(string id,string item)=>Node(id).Inventory.Count(item);
            int Supply(string id)=>Node(id).Reservoirs.Single(r=>r.Key=="supply").Units;
            int CleanTotal(string id)=>Node(id+"-source").FluidUnits+Node(id+"-in").FluidUnits+Supply(id);
            int DirtyTotal(string id)=>Node(id).FluidUnits+Node(id+"-out").FluidUnits+Node(id+"-sink").FluidUnits;
            double WasteMass(string id) {double mass=0;foreach(string key in new[]{id,id+"-out",id+"-sink"}){var lots=Node(key).FluidLots;for(int i=0;i<lots.Count;i++)mass+=lots[i].PollutionMass;}return mass;}
            int TotalFeces()=>world.Facilities.Snapshots.Sum(n=>n.Inventory.Count("raw-feces"))+world.Construction.Workforce.WorkerSnapshots.Sum(w=>w.Bag.Count("raw-feces"))+world.Construction.Ground.PileSnapshots.Sum(p=>p.Inventory.Count("raw-feces"));
            void BeginFecesAccounting() {
                fecesBeforeComposting=TotalFeces();additionalFeces=0;observedToiletEvents.Clear();
                foreach(string person in people)foreach(var entry in world.Residents.GetRecentActivity(person))
                    if(entry.KindId=="journal:facility-use" && entry.Description.Contains(latrine)) observedToiletEvents.Add(entry.EventId);
                trackingFeces=true;
            }
            void VerifyFecesAccounting() {
                ObserveFeces();
                int fertilizer=world.Facilities.Snapshots.Sum(n=>n.Inventory.Count("compost"))+world.Construction.Workforce.WorkerSnapshots.Sum(w=>w.Bag.Count("compost"))+world.Construction.Ground.PileSnapshots.Sum(p=>p.Inventory.Count("compost"));
                int produced=fertilizer+1;
                Assert.That(produced,Is.GreaterThanOrEqualTo(2));Assert.That(produced%2,Is.Zero);
                Assert.That(TotalFeces(),Is.EqualTo(fecesBeforeComposting+additionalFeces-produced/2*4));
                log.WriteLine($"CONSERVATION initialFeces={fecesBeforeComposting} newToiletOutputs={additionalFeces} compostProduced={produced} compostSown=1 fecesRemaining={TotalFeces()}");
            }
            void ObserveFeces() {
                if(!trackingFeces)return;
                foreach(string person in people)foreach(var entry in world.Residents.GetRecentActivity(person))
                    if(entry.KindId=="journal:facility-use" && entry.Description.Contains(latrine) && observedToiletEvents.Add(entry.EventId)) additionalFeces+=entry.Count;
            }
            int Uses(string person,string facility)=>world.Residents.GetRecentActivity(person).Where(e=>e.KindId=="journal:facility-use"&&e.Description.Contains(facility)).Sum(e=>e.Count);
            GridWorldSaveData Checkpoint()=>GridWorldPersistence.CaptureForSceneReload(world);
            void Reload(GridWorldSaveData saved,string phase) {
                string json=JsonUtility.ToJson(saved);File.WriteAllText(EvidencePath(phase+".json"),json);
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(json),world,out var restored,out var reason),Is.True,reason);
                world=restored;host.ReplaceWorld(world,host.Coordinates);log.WriteLine("RELOAD "+phase);
            }
            void RoundTrip(string phase) {ObserveFeces();host.SetSimulationSpeed(0);Reload(Checkpoint(),phase);host.SetSimulationSpeed(1);}
            IEnumerator Wait(Func<bool> ready,string phase) {
                double start=Time.realtimeSinceStartupAsDouble,next=start;
                while(!ready() && Time.realtimeSinceStartupAsDouble-start<150) {
                    ObserveFeces();
                    if(Time.realtimeSinceStartupAsDouble>=next) {
                        log.WriteLine("WAIT "+phase+" game="+world.Facilities.SimulatedSeconds);
                        foreach(string person in people) {var r=Resident(person);world.Construction.Workforce.TryReadWorker(person,out var w);log.WriteLine($"ACTOR {person} {w.Cell} {w.Stage} {r.ActivityId} {r.TargetId} {r.FacilityUseSeconds:R}");}
                        next+=10;
                    }
                    yield return null;
                }
                Assert.That(ready(),Is.True,phase);
            }
            void Camera(int x)=>camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x+.5f,row+2.2f,-10));
            void Render() {
                camera.targetTexture=target;UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,new UnityEngine.Rendering.RenderPipeline.StandardRequest{destination=target});
                var active=RenderTexture.active;try{RenderTexture.active=target;pixels.ReadPixels(new Rect(0,0,1280,720),0,0);pixels.Apply();}finally{RenderTexture.active=active;camera.targetTexture=previous;}
            }
            IEnumerator Clip(string phase,int x,int seconds,Func<bool> until=null) {
                string folder=EvidencePath(phase+"-frames");Directory.CreateDirectory(folder);Camera(x);
                double start=Time.realtimeSinceStartupAsDouble,next=start;int frame=0;
                while(Time.realtimeSinceStartupAsDouble-start<seconds && (until==null || !until())) {
                    if(Time.realtimeSinceStartupAsDouble<next){yield return null;continue;}
                    ObserveFeces();Render();var data=pixels.GetRawTextureData<byte>();
                    for(int i=0;i<data.Length;i+=4){bitmap[54+i]=data[i+2];bitmap[55+i]=data[i+1];bitmap[56+i]=data[i];bitmap[57+i]=255;}
                    File.WriteAllBytes(Path.Combine(folder,frame.ToString("D5")+".bmp"),bitmap);
                    trace.WriteLine($"{phase}\t{frame}\t{Time.realtimeSinceStartupAsDouble:R}\t{world.Facilities.SimulatedSeconds:R}\t{TotalFeces()}");
                    frame++;next=start+frame*.05;yield return null;
                }
                log.WriteLine("CLIP "+phase+" frames="+frame);
            }
        }
    }
}
