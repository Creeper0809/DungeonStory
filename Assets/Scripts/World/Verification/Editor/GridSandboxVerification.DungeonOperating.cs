using DungeonStory.World.Runtime;
using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureDungeonOperating()
        {
            var world=host.World;var camera=host.WorldCamera;
            Assert.That(world.Facilities.TryGetSnapshot("demo-supplies",out var supply),Is.True);
            int x0=supply.Cell.X-28,y0=supply.Cell.Y;
            var people=world.Construction.Workforce.WorkerSnapshots.Where(w=>world.Residents.TryRead(w.Id,out _)).Select(w=>w.Id).ToArray();
            bool fullFilm=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FULL_GAMEPLAY")=="1";
            bool diningLife=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DINING_LIFE")=="1";
            bool liquidSlime=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SLIME_LIQUID")=="1";
            string slime=people.FirstOrDefault(id=>world.Appearance.TryRead(id,out var look)&&look.Species=="slime");
            if(diningLife)Assert.That(world.EquipmentQuery.ReadLoadout(slime).Count,Is.EqualTo(5),"Slime default garments are real equipment");
            if(liquidSlime)DungeonStory.World.Presentation.CharacterAppearanceVisualVerification.VerifyLiquidMask(world,slime,people.First(id=>id!=slime),EvidencePath("liquid-mask.txt"));
            Assert.That(people.Length,Is.EqualTo(6));
            string folder=EvidencePath("frames");Directory.CreateDirectory(folder);
            using var report=new StreamWriter(EvidencePath("operation.txt")){AutoFlush=true};
            using var trace=new StreamWriter(EvidencePath("operation.tsv"));
            using var actors=new StreamWriter(EvidencePath("actors.tsv"));
            trace.WriteLine("frame\trealtime\tgameTime\tkitchen\tcustomers\tsales\tbagUnits\tmeals");
            actors.WriteLine("frame\tactor\tx\ty\tstage\tactivity\taction\ttarget\tbag\tmeals\tdiningX\tdiningY");
            File.WriteAllText(EvidencePath("original-start.json"),JsonUtility.ToJson(GridWorldPersistence.Capture(world),true));
            const int width=1280,height=720;
            var originalTarget=camera.targetTexture;var originalUi=uiTarget;
            var originalPosition=camera.transform.position;float originalSize=camera.orthographicSize,originalAspect=camera.aspect;
            var scene=new RenderTexture(width,height,24,RenderTextureFormat.ARGBHalf);scene.Create();
            var display=new RenderTexture(width,height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);display.Create();
            var overlay=new RenderTexture(width,height,24);overlay.Create();
            var pixels=new Texture2D(width,height,TextureFormat.RGBA32,false);
            var hud=new Texture2D(width,height,TextureFormat.RGBA32,false);
            byte[] motionBitmap=null;
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FLOOR_VISIBILITY")=="1" || fullFilm || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DEMO_RESEARCH")=="1" || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TERRAIN_HAUL")=="1" || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LEDGE_CONTINUITY")=="1" || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FOOD_SELF_SUFFICIENCY")=="1" || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DEMO_OPERATION")=="1" || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CHARACTER_MOTION")=="1" || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PRIMITIVE_OPERATING")=="1" || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SEWAGE")=="1" || System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BREAKDOWN_EPISODES")=="1")
            {
                // Compress after capture: PNG encoding must not determine the visible movement cadence.
                motionBitmap=new byte[54+width*height*4];
                using var writer=new BinaryWriter(new MemoryStream(motionBitmap));
                writer.Write((ushort)0x4d42);writer.Write(motionBitmap.Length);writer.Write(0);writer.Write(54);
                writer.Write(40);writer.Write(width);writer.Write(height);writer.Write((ushort)1);writer.Write((ushort)32);
                writer.Write(0);writer.Write(width*height*4);writer.Write(0);writer.Write(0);writer.Write(0);writer.Write(0);
            }
            try
            {
                camera.targetTexture=scene;camera.aspect=width/(float)height;uiTarget=overlay;capturedPanel.targetTexture=overlay;
                SetView(18,11.25f);
                for(int i=0;i<8;i++)yield return null;
                Capture(EvidencePath("original-start.png"));
                if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_GROUNDWATER")=="darkness")
                {
                    var film=CaptureDarknessCoverage(camera,Capture);
                    try{while(film.MoveNext())yield return film.Current;}
                    finally{(film as IDisposable)?.Dispose();}
                    yield break;
                }

                if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_GROUNDWATER")=="frequency")
                {
                    var frequency=CaptureGenerationFrequency(camera,Capture);
                    try{while(frequency.MoveNext())yield return frequency.Current;}
                    finally{(frequency as IDisposable)?.Dispose();}
                    yield break;
                }
                if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_GROUNDWATER")=="1")
                {
                    var groundwater=CaptureGroundwater(camera,Capture);
                    try{while(groundwater.MoveNext())yield return groundwater.Current;}
                    finally{(groundwater as IDisposable)?.Dispose();}
                    yield break;
                }
                if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SURFACE_JUNCTIONS")=="1")
                {
                    var junctions=CaptureSurfaceJunctions(camera,Capture);
                    try{while(junctions.MoveNext())yield return junctions.Current;}
                    finally{(junctions as IDisposable)?.Dispose();}
                    yield break;
                }
                if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FLOOR_VISIBILITY")=="1")
                {
                    var film=CaptureFloorVisibility(camera,Capture);
                    try{while(film.MoveNext())yield return film.Current;}
                    finally{(film as IDisposable)?.Dispose();}
                    yield break;
                }

                if(fullFilm)
                {
                    // Install real lighting using starting stock and residents, keeping darkness/visibility active.
                    var lights=new System.Collections.Generic.List<string>();
                    foreach(int x in new[]{0,19,21,29,33})
                    {
                        string id="film-torch-"+x;
                        bool accepted=world.Construction.TryStart(id,"cave-torch",new CellCoord(x0+x,y0),0,out var why);
                        report.WriteLine($"Lighting construction {id}: {accepted} {why}");
                        if(accepted)lights.Add(id);
                    }
                    Assert.That(lights.Count,Is.GreaterThanOrEqualTo(3));
                    host.SetSimulationSpeed(3);double lightingStart=Time.realtimeSinceStartupAsDouble;
                    while(lights.Any(id=>!world.Facilities.Contains(id)) && Time.realtimeSinceStartupAsDouble-lightingStart<120)
                        yield return null;
                    Assert.That(lights.All(id=>world.Facilities.Contains(id)),Is.True,"Residents must build the requested lights from real stock.");
                    host.SetSimulationSpeed(0);yield return null;
                    report.WriteLine("Lighting ready: "+string.Join(",",lights));
                    Capture(EvidencePath("lit-start.png"));
                }

                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DEMO_RESEARCH") == "1")
                {
                    var research=CaptureDemoResearch(camera,Capture,people);
                    try { while(research.MoveNext()) yield return research.Current; }
                    finally { (research as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FOREST_SCENERY") == "1")
                {
                    var forest=CaptureForestScenery(camera,Capture);
                    try { while(forest.MoveNext()) yield return forest.Current; }
                    finally { (forest as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DOOR_ACCESS") == "1")
                {
                    var doors = CaptureDoorAccess(camera, Capture, people);
                    try { while (doors.MoveNext()) yield return doors.Current; }
                    finally { (doors as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TERRAIN_HAUL") == "1")
                {
                    var hauling=CaptureTerrainHauling(camera,Capture,people);
                    try { while(hauling.MoveNext()) yield return hauling.Current; }
                    finally { (hauling as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_TERRAIN_SURFACE") == "1")
                {
                    var terrain=CaptureTerrainSurface(camera,Capture);
                    try { while(terrain.MoveNext()) yield return terrain.Current; }
                    finally { (terrain as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CROP_ART") == "1")
                {
                    var crops=CaptureCropStageArt(camera,Capture,people);
                    try { while(crops.MoveNext()) yield return crops.Current; }
                    finally { (crops as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LEDGE_CONTINUITY") == "1")
                {
                    var ledges=CaptureLedgeContinuity(camera,Capture,people);
                    try { while(ledges.MoveNext()) yield return ledges.Current; }
                    finally { (ledges as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_FOOD_SELF_SUFFICIENCY") == "1")
                {
                    var food = CaptureFoodSelfSufficiency(camera, Capture, people);
                    try { while (food.MoveNext()) yield return food.Current; }
                    finally { (food as IDisposable)?.Dispose(); }
                    yield break;
                }
                if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DEMO_OPERATION") == "1")
                {
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RAID_OVERLAP_CHECK") == "1")
                    {
                    DungeonStory.Tests.WorldContracts.RaidObjectiveContractTests.DirectRaidAdmissionStartsWhileExistingCustomersEvacuate(false);
                    DungeonStory.Tests.WorldContracts.RaidObjectiveContractTests.DirectRaidAdmissionStartsWhileExistingCustomersEvacuate(true);
                    DungeonStory.Tests.WorldContracts.RaidObjectiveContractTests.ScheduledRaidWaitsForEvacuationAndProtectsTheShopUntilTheLastExit();
                    DungeonStory.Tests.WorldContracts.RaidObjectiveContractTests.DownedCustomerIsCarriedOutBeforeTheRaidAcrossReload();
                    File.WriteAllText(EvidencePath("raid-overlap-contracts.txt"), "PASS direct and scheduled arrivals during evacuation; mixed checkpoint; returned goods; downed guest evacuation; reopening.\n");
                    }
                    string checkpoint = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DEMO_CHECKPOINT");
                    if (string.IsNullOrWhiteSpace(checkpoint))
                    {
                        checkpoint = EvidencePath("prepared");
                        var prepare = DungeonStory.World.Presentation.DemoOperatingVerification.Prepare(host, checkpoint);
                        try { while (prepare.MoveNext()) yield return prepare.Current; }
                        finally { (prepare as IDisposable)?.Dispose(); }
                    }
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_DEMO_PREPARE_ONLY") != "1")
                    {
                        var operating = DungeonStory.World.Presentation.DemoOperatingVerification.Run(host, checkpoint, EvidencePath("operation"), 4, Capture);
                        try { while (operating.MoveNext()) yield return operating.Current; }
                        finally { (operating as IDisposable)?.Dispose(); }
                    }
                    Capture(EvidencePath("grown-demo.png"));
                    yield break;
                }
                if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BREAKDOWN_EPISODES")=="1")
                {
                    var breakdowns=CaptureBreakdownEpisodes(camera,Capture);
                    try {while(breakdowns.MoveNext())yield return breakdowns.Current;}
                    finally{(breakdowns as IDisposable)?.Dispose();}
                    yield break;
                }
                if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SEWAGE")=="1")
                {
                    var sewage = CaptureSewage(camera, Capture);
                    try { while(sewage.MoveNext()) yield return sewage.Current; }
                    finally { (sewage as IDisposable)?.Dispose(); }
                    yield break;
                }
                if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_PRIMITIVE_OPERATING")=="1" ||
                   System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DEMO_STALL")=="1")
                {
                    var operating = CaptureAutonomousOperating(world, camera, Capture, people);
                    try { while(operating.MoveNext()) yield return operating.Current; }
                    finally { (operating as IDisposable)?.Dispose(); }
                    if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_DEMO_STALL") == "1") yield break;
                    var primitive = CapturePrimitiveCare(camera, Capture);
                    try { while(primitive.MoveNext()) yield return primitive.Current; }
                    finally { (primitive as IDisposable)?.Dispose(); }
                    yield break;
                }
                if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WORKPIECES")=="1")
                {
                    var workFilm=CaptureWorksiteMaterials(world,camera,Capture,people);
                    try{while(workFilm.MoveNext())yield return workFilm.Current;}
                    finally{(workFilm as IDisposable)?.Dispose();}
                    yield break;
                }
                if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SLIME_DIGESTION")=="1")
                {
                    var digestionFilm=CaptureSlimeDigestion(world,camera,Capture,people,slime);
                    try{while(digestionFilm.MoveNext())yield return digestionFilm.Current;}
                    finally{(digestionFilm as IDisposable)?.Dispose();}
                    yield break;
                }
                if(liquidSlime&&System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SLIME_STILL")=="1")
                {
                    // Recording only: the normal draft command holds the actor while world time advances.
                    foreach(string id in people)
                        Assert.That(world.CharacterOrderCommands.TrySetDrafted(id,true,out var holdReason),Is.True,holdReason);
                    if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_SLIME_SURFACES")=="1")
                    {
                        DungeonStory.World.Presentation.CharacterAppearanceVisualVerification.VerifyContactWetness(world,slime,people.First(id=>id!=slime),EvidencePath("contact-wetness.txt"));
                        double warmUntil=world.Facilities.SimulatedSeconds+15;
                        host.SetSimulationSpeed(4);
                        while(world.Facilities.SimulatedSeconds<warmUntil)yield return null;
                    }
                    host.SetSimulationSpeed(1);
                    for(int settle=0;settle<20;settle++)yield return null;
                    world.Construction.Workforce.TryReadWorker(slime,out var held);
                    var view=host.GetComponentInChildren<DungeonStory.World.Presentation.GridFacilityView>();
                    var feet=view.GetDisplayedWorkerPosition(held,Array.IndexOf(people,slime));
                    camera.orthographicSize=1.55f;
                    camera.transform.position=new Vector3(feet.x,feet.y+.65f,originalPosition.z);
                    double stillStart=Time.realtimeSinceStartupAsDouble;
                    for(int frame=0;frame<240;frame++)
                    {
                        while(Time.realtimeSinceStartupAsDouble<stillStart+frame*.05)yield return null;
                        world.Construction.Workforce.TryReadWorker(slime,out var now);
                        Assert.That(now.Cell,Is.EqualTo(held.Cell),"Drafted slime stays at the same cell");
                        var currentFeet=view.GetDisplayedWorkerPosition(now,Array.IndexOf(people,slime));
                        Assert.That(Vector3.Distance(currentFeet,feet),Is.LessThan(.01f),"Displayed feet stay still");
                        Capture(Path.Combine(folder,frame.ToString("D4")+".png"));
                        trace.WriteLine($"{frame}\t{Time.realtimeSinceStartupAsDouble:R}\t{world.Facilities.SimulatedSeconds:R}\tFalse\t0\t0\t0\t0");
                        yield return null;
                    }
                    report.WriteLine("STILL_CAPTURE PASS: 240 continuous frames, 20fps, 1x world time, public draft command, fixed camera/feet; original clothing retained.");
                    yield break;
                }
                // These are explicit recording inputs, not changes to the shipped starting scenario.
                Assert.That(world.Facilities.TryDepositItem("demo-supplies","survival:preserved_food",4),Is.True,"Four additional ingredient units for this recording only");
                Assert.That(world.Residents.TrySetSchedule(people[0],0,24,ResidentScheduleSlot.Work),Is.True);
                foreach(var kind in ResidentWorkKinds.Supported)
                    Assert.That(world.Residents.TrySetWorkPriority(people[0],kind,kind==ResidentWorkKinds.Cooking?1:3),Is.True);
                report.WriteLine("Actual DemoTitle new-game seed61429 / selected settlement / six starting residents. Original layout, inventory, needs and AI retained. Recording inputs: four preserved-food units added to supplies, one cook work schedule, kitchen construction command at 6sec, up to three explicit diner admissions. No direct work completion or need edits. Gameplay assets are unchanged.");
                host.SetSimulationSpeed(1);double began=Time.realtimeSinceStartupAsDouble;
                bool buildIssued=false,cookAssigned=false;int admitted=0,maxCargo=0,maxGuests=0;double nextGuest=0;
                bool mealRestored=false;int maxEating=0;
                for(int frame=0;frame<(fullFilm?2400:diningLife?1200:1800);frame++)
                {
                    while(Time.realtimeSinceStartupAsDouble<began+frame*.05)yield return null;
                    double elapsed=Time.realtimeSinceStartupAsDouble-began;
                    if(!buildIssued&&elapsed>=6)
                    {
                        bool accepted=world.Construction.TryStart("operation-kitchen","restaurant-kitchen",new CellCoord(x0+25,y0),0,out var reason);
                        report.WriteLine($"Kitchen construction command: accepted={accepted}, reason={reason}");buildIssued=true;
                    }
                    bool kitchen=world.Facilities.TryGetSnapshot("operation-kitchen",out _);
                    if(kitchen&&!cookAssigned)
                    {
                        cookAssigned=world.Shops.TryAssignCook("operation-kitchen",people[0]);
                        report.WriteLine($"Cook assigned={cookAssigned} resident={people[0]} elapsed={elapsed:F2}");
                        if(cookAssigned)Assert.That(world.Shops.TrySetMenuPrice("operation-kitchen","ration-plate",3),Is.True);
                    }
                    if(cookAssigned&&admitted<3&&elapsed>=nextGuest)
                    {
                        bool accepted=world.Shops.TryAdmitDiner(new CellCoord(x0,y0),10,"operation-kitchen","ration-plate");
                        report.WriteLine($"Diner admission {admitted}: accepted={accepted} elapsed={elapsed:F2}");
                        if(accepted)
                        {
                            admitted++;
                            // Same starting clothes used by the existing visitor visual proof.
                            foreach(var guest in world.Shops.Customers.Where(c=>world.EquipmentQuery.ReadLoadout(c.CharacterId).Count==0))
                                Assert.That(world.TryGrantStartingEquipmentForSetup(guest.CharacterId,new[]{"equipment-item:clothing:underwear","equipment-item:clothing:shirt","equipment-item:clothing:trousers","equipment-item:clothing:shoes"}),Is.True);
                        }
                        nextGuest=elapsed+10;
                    }
                    // One continuous world. Wide view, operating room, sleeping room, wide view.
                    float t=(float)elapsed;
                    float focus=t<12?18:t<40?26:t<50?10:t<60?18:t<80?26:18;
                    float size=t<12||(t>=50&&t<60)||t>=80?11.25f:6.3f;
                    if(fullFilm){focus=t<50?18:t<90?26:29;size=t<50?11.25f:8.25f;}
                    if(diningLife&&t>=12){focus=25;size=4.3f;}
                    if(liquidSlime)
                    {
                        world.Construction.Workforce.TryReadWorker(slime,out var movingSlime);
                        var at=host.GetComponentInChildren<DungeonStory.World.Presentation.GridFacilityView>().GetDisplayedWorkerPosition(movingSlime,Array.IndexOf(people,slime));
                        focus=at.x-x0;size=2.5f;
                    }
                    camera.orthographicSize=Mathf.Lerp(camera.orthographicSize,size,.12f);
                    camera.transform.position=Vector3.Lerp(camera.transform.position,host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x0+focus,y0+1.4f,-10)),.12f);
                    int cargo=0,meals=0,eating=0;
                    foreach(var id in people)
                    {
                        world.Construction.Workforce.TryReadWorker(id,out var w);world.Residents.TryRead(id,out var resident);
                        cargo+=w.Bag.CountedTotal;meals+=resident.Meals;
                        if(resident.EatingStockedMeal)eating++;
                        if(diningLife&&!mealRestored&&resident.EatingStockedMeal&&resident.StockedMealProgress>.2)
                        {
                            var checkpoint=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
                            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint,world,out var resumed,out var error),Is.True,error);
                            resumed.Residents.TryRead(id,out var after);
                            Assert.That(after.StockedMealProgress,Is.EqualTo(resident.StockedMealProgress).Within(.0001));
                            Assert.That(after.Meals,Is.EqualTo(resident.Meals));
                            Assert.That(resumed.EquipmentQuery.ReadLoadout(slime).Count,Is.EqualTo(5));
                            for(int step=0;step<60;step++) resumed.Tick(.05,new DungeonStory.World.Environment.EnvironmentStepInputs(20,80));
                            resumed.Residents.TryRead(id,out var finished);
                            Assert.That(finished.Meals,Is.EqualTo(resident.Meals+1),"Restored serving completes once");
                            checkpoint.construction.workers.Single(w=>w.id==slime).body.ageYears=5;
                            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint,world,out _,out _),Is.False,"Blob-stage anatomy rejects adult garment mounts before rendering");
                            report.WriteLine($"Mid-meal JSON restoration PASS actor={id} progress={after.StockedMealProgress:F2}; completes once after resuming; slime garments retained; juvenile with adult mounts rejected.");
                            mealRestored=true;
                        }
                        if(frame%20==0)
                        {
                            var view=host.GetComponentInChildren<DungeonStory.World.Presentation.GridFacilityView>();
                            var atSeat=view.GetDisplayedWorkerPosition(w,Array.IndexOf(people,id));
                            bool seated=resident.EatingStockedMeal;
                            actors.WriteLine($"{frame}\t{id}\t{w.Cell.X}\t{w.Cell.Y}\t{w.Stage}\t{resident.ActivityId}\t{resident.Action}\t{resident.TargetId}\t{w.Bag.CountedTotal}\t{resident.Meals}\t{(seated?atSeat.x:float.NaN)}\t{(seated?atSeat.y:float.NaN)}");
                        }
                    }
                    maxCargo=Math.Max(maxCargo,cargo);maxGuests=Math.Max(maxGuests,world.Shops.Customers.Count);
                    maxEating=Math.Max(maxEating,eating);
                    if(!fullFilm || (frame>=160&&frame<360) || (frame>=1300&&frame<1500) || (frame>=2100&&frame<2300))
                        Capture(Path.Combine(folder,frame.ToString("D4")+(fullFilm?".bmp":".png")));
                    trace.WriteLine($"{frame}\t{Time.realtimeSinceStartupAsDouble:R}\t{world.Facilities.SimulatedSeconds:R}\t{kitchen}\t{world.Shops.Customers.Count}\t{world.Shops.CompletedSales}\t{cargo}\t{meals}");
                    if(frame%200==0){trace.Flush();actors.Flush();report.WriteLine($"Progress frame={frame} game={world.Facilities.SimulatedSeconds:F1} kitchen={kitchen} guests={world.Shops.Customers.Count} sales={world.Shops.CompletedSales} meals={meals} cargo={cargo}");}
                    yield return null;
                }
                host.SetSimulationSpeed(0);SetView(18,11.25f);yield return null;
                Capture(EvidencePath("overview.png"));
                SetView(26,6.3f);yield return null;Capture(EvidencePath("dining.png"));
                if(diningLife)
                {
                    Assert.That(mealRestored,Is.True);Assert.That(maxEating,Is.GreaterThan(0));
                    world.Construction.Workforce.TryReadWorker(slime,out var gelatin);
                    SetView(gelatin.Cell.X-x0,2.7f);yield return null;Capture(EvidencePath("slime.png"));
                    report.WriteLine($"DINING_LIFE PASS stocked meals observed, max simultaneous residents={maxEating}; slime equipment={world.EquipmentQuery.ReadLoadout(slime).Count}.");
                }
                File.WriteAllText(EvidencePath("operating-end.json"),JsonUtility.ToJson(GridWorldPersistence.Capture(world),true));
                report.WriteLine($"CAPTURE_COMPLETE maxCargo={maxCargo}, maxGuests={maxGuests}, admitted={admitted}, sales={world.Shops.CompletedSales}, kitchen={world.Facilities.TryGetSnapshot("operation-kitchen",out _)}. Completion counts are observations, not forced success requirements.");
            }
            finally
            {
                host.SetSimulationSpeed(0);camera.targetTexture=originalTarget;camera.aspect=originalAspect;camera.orthographicSize=originalSize;camera.transform.position=originalPosition;
                uiTarget=originalUi;capturedPanel.targetTexture=originalUi;
                scene.Release();display.Release();overlay.Release();UnityEngine.Object.Destroy(scene);UnityEngine.Object.Destroy(display);UnityEngine.Object.Destroy(overlay);UnityEngine.Object.Destroy(pixels);UnityEngine.Object.Destroy(hud);
            }
            void SetView(float x,float size){camera.orthographicSize=size;camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x0+x,y0+1.4f,-10));}
            void Capture(string path)
            {
                camera.Render();ClearDemoUiTarget();RenderOffscreenPanels();var old=RenderTexture.active;
                try
                {
                    bool srgb=GL.sRGBWrite;
                    try{GL.sRGBWrite=QualitySettings.activeColorSpace==ColorSpace.Linear;Graphics.Blit(scene,display);}finally{GL.sRGBWrite=srgb;}
                    RenderTexture.active=display;pixels.ReadPixels(new Rect(0,0,width,height),0,0,false);
                    RenderTexture.active=overlay;hud.ReadPixels(new Rect(0,0,width,height),0,0,false);
                    var p=pixels.GetRawTextureData<Color32>();var u=hud.GetRawTextureData<Color32>();
                    for(int i=0;i<p.Length;i++){var a=u[i];var b=p[i];int inv=255-a.a;p[i]=new Color32((byte)((a.r*a.a+b.r*inv)/255),(byte)((a.g*a.a+b.g*inv)/255),(byte)((a.b*a.a+b.b*inv)/255),255);}
                    if(motionBitmap!=null && (Path.GetFileName(Path.GetDirectoryName(path))=="cooking-frames" || Path.GetExtension(path)==".bmp"))
                    {
                        for(int i=0;i<p.Length;i++)
                        {var color=p[i];int at=54+i*4;motionBitmap[at]=color.b;motionBitmap[at+1]=color.g;motionBitmap[at+2]=color.r;motionBitmap[at+3]=255;}
                        File.WriteAllBytes(Path.ChangeExtension(path,".bmp"),motionBitmap);
                    }
                    else {pixels.Apply(false);File.WriteAllBytes(path,pixels.EncodeToPNG());}
                }
                finally{RenderTexture.active=old;}
            }
        }
    }
}
