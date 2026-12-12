using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureCropStageArt(Camera camera,Action<string> capture,string[] people)
        {
            host.SetSimulationSpeed(0);var world=host.World;
            bool dailyWater=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CROP_WATER_DAY")=="1";
            bool placementOnly=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CROP_CLEARANCE")=="1";
            const string farm="crop-art-field";
            using var log=new StreamWriter(EvidencePath("crop-stages.txt")){AutoFlush=true};
            camera.orthographicSize=2.8125f;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(43.5f,11.25f,-10));
            var ground=world.Construction.Ground;
            var obstructing=ground.NodeSnapshots.Where(n=>n.Cell.Y==10&&n.Cell.X>=42&&n.Cell.X<45).ToArray();
            bool constructionFilm=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_CROP_BUILD_CLEARANCE")=="1";
            var preparing=PrepareCropConstruction(farm,people,obstructing,capture,log,constructionFilm);
            try { while(preparing.MoveNext())yield return preparing.Current; }
            finally { (preparing as IDisposable)?.Dispose(); }
            if(constructionFilm)yield break;
            string reason;
            Assert.That(world.Facilities.TryRequestStock("demo-supplies","raw-water",24),Is.True);
            for(int s=1;s<=3;s++)Assert.That(world.Crops.TrySelectCrop(farm,"slot-"+s,"sun-grain",out reason),Is.True,reason);
            foreach(string id in people)
            {
                Assert.That(world.Residents.TrySetWorkPriority(id,ResidentWorkKinds.Cultivation,1),Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(id,ResidentWorkKinds.Hauling,2),Is.True);
            }
            foreach(string id in people)
                for(int h=0;h<24;h++) Assert.That(world.Residents.ScheduleAt(id,h),Is.EqualTo(
                    h<6||h>=22?ResidentScheduleSlot.Sleep:h>=8&&h<18?ResidentScheduleSlot.Work:ResidentScheduleSlot.Leisure));
            camera.orthographicSize=2.8125f;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(43.5f,11.25f,-10));
            log.WriteLine("Controlled setup: one soil planter constructed after normal resident resource clearing, and a 24 raw-water warehouse target. Original six residents/needs and default daytime schedules; no night shift. AI gathering/sowing/watering, authored growth speed; no resource or crop phase injection. Screens follow slot-1.");
            // Two day/night cycles allow real daylight-limited growth and overnight care.
            var seen=new HashSet<string>();double deadline=Time.realtimeSinceStartupAsDouble+480,nextState=0;
            double firstWater=-1,previousMoisture=0;int nightWaterings=0;bool fullDay=false,nightShot=false;
            host.SetSimulationSpeed(4);
            while((seen.Count<4 || dailyWater&&!fullDay) && Time.realtimeSinceStartupAsDouble<deadline)
            {
                world.Crops.TryRead(farm,"slot-1",out var p);
                double game=world.Facilities.SimulatedSeconds;int hour=world.Calendar.Hour;
                if(dailyWater)
                {
                    if(p.Moisture>previousMoisture+.1)
                    {
                        if(firstWater<0){firstWater=game;Assert.That(hour,Is.InRange(8,17),"first watering during daytime work");}
                        if(hour<6||hour>=22)nightWaterings++;
                        log.WriteLine($"WATER game={game:F2} day={world.Calendar.Day} hour={hour} moisture={p.Moisture:F3}");
                        var entries=people.SelectMany(id=>world.Residents.GetRecentActivity(id)
                            .Where(e=>e.Description.Contains("관수 · 햇빛 곡물")).Select(e=>id+": "+e.Description)).ToArray();
                        Assert.That(entries,Is.Not.Empty,"completed watering must use the existing resident journal");
                        foreach(string entry in entries)log.WriteLine("JOURNAL "+entry);
                    }
                    previousMoisture=p.Moisture;
                    if(firstWater>=0)
                    {
                        Assert.That(p.GrowingCrop!=null||p.Harvests>0,Is.True,"watered crop must survive until harvest");
                        if(!nightShot&&hour==2)
                        {
                            nightShot=true;capture(EvidencePath("overnight.png"));
                            log.WriteLine($"OVERNIGHT game={game:F2} moisture={p.Moisture:F3} damage={p.Damage:F3}");
                        }
                        if(!fullDay&&game-firstWater>=600)
                        {
                            fullDay=true;capture(EvidencePath("next-day.png"));
                            log.WriteLine($"FULL_DAY elapsed={game-firstWater:F2} moisture={p.Moisture:F3} damage={p.Damage:F3} harvests={p.Harvests}");
                        }
                    }
                }
                if(Time.realtimeSinceStartupAsDouble>=nextState)
                {
                    log.WriteLine($"STATE game={world.Facilities.SimulatedSeconds:F2} crop={p.GrowingCrop} stage={p.Stage} growth={p.Growth:F2} moisture={p.Moisture:F2} damage={p.Damage:F2} job={p.Job} status={p.Status} worker={p.Worker}");
                    nextState=Time.realtimeSinceStartupAsDouble+10;
                }
                if(p.GrowingCrop!=null && seen.Add(p.Stage))
                {
                    host.SetSimulationSpeed(0);for(int n=0;n<5;n++)yield return null;
                    capture(EvidencePath(p.Stage+".png"));
                    log.WriteLine($"STAGE {p.Stage} game={world.Facilities.SimulatedSeconds:F2} growth={p.Growth:F2} moisture={p.Moisture:F2} harvests={p.Harvests}");
                    if(placementOnly&&p.Stage=="growing")
                    {
                        log.WriteLine("PASS cleared plot, autonomous sowing/watering and actual growing crop screen.");
                        yield break;
                    }
                    host.SetSimulationSpeed(4);
                }
                yield return null;
            }
            host.SetSimulationSpeed(0);
            Assert.That(seen.SetEquals(new[]{"sprout","growing","ripening","ripe"}),Is.True,"all authored stages must be reached by normal growth");
            if(dailyWater){Assert.That(fullDay&&nightShot,Is.True);Assert.That(nightWaterings,Is.Zero);log.WriteLine("PASS daytime-only watering: full day survival, no night watering, original schedules, mature crop.");}
            log.WriteLine("PASS actual Play rendered all four authored stages after autonomous sowing/watering and normal growth.");
        }
        private static IEnumerator PrepareCropConstruction(string farm,string[] people,
            DungeonStory.World.Construction.GroundNodeSnapshot[] obstructing,Action<string> capture,StreamWriter log,bool film)
        {
            var world=host.World;var ground=world.Construction.Ground;var cell=new CellCoord(42,10);
            if(film)Assert.That(obstructing,Is.Not.Empty,"original tree must still be present when ordering construction");
            if(obstructing.Length>0)
                Assert.That(world.Facilities.TryPlaceForSetup(farm,"soil-planter",cell,0,out _),Is.False);
            Assert.That(world.Construction.CanStart(farm,"soil-planter",cell,0,out var reason),Is.True,reason);
            Assert.That(world.Construction.TryStart(farm,"soil-planter",cell,0,out reason),Is.True,reason);
            Assert.That(world.Construction.TryStart(farm+"-duplicate","soil-planter",cell,0,out _),Is.False);
            foreach(var original in obstructing)
                Assert.That(ground.TryReadNode(original.Cell,out var node)&&node.OrderedUnits==original.Units,Is.True,
                    "the blueprint alone must request clearing without a harvest designation");
            foreach(string id in people)
            {
                Assert.That(world.Residents.TrySetWorkPriority(id,ResidentWorkKinds.Construction,1),Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(id,ResidentWorkKinds.Hauling,2),Is.True);
            }
            for(int i=0;i<5;i++)yield return null;
            capture(EvidencePath("blueprint-tree.png"));
            log.WriteLine("BUILD queued while tree present; no manual harvest order, no stock injection, no setup installation.");
            string folder=EvidencePath("clearance-frames");if(film)Directory.CreateDirectory(folder);
            using var timing=film?new StreamWriter(EvidencePath("clearance-frames.csv")){AutoFlush=true}:null;
            timing?.WriteLine("frame,realSeconds,gameSeconds,phase");
            int frame=0;bool cleared=false,delivered=false,building=false;double start=Time.realtimeSinceStartupAsDouble,next=start,deadline=start+180;
            host.SetSimulationSpeed(4);
            try
            {
                while(!world.Facilities.TryGetSnapshot(farm,out _)&&Time.realtimeSinceStartupAsDouble<deadline)
                {
                    bool treesRemain=obstructing.Any(n=>ground.TryReadNode(n.Cell,out _));
                    var site=world.Construction.SiteSnapshots.Single(s=>s.Id==farm);
                    if(treesRemain)
                    {
                        Assert.That(site.WorkDone,Is.Zero);
                        Assert.That(site.Delivered.Total,Is.Zero,"materials must wait until trees are cleared");
                    }
                    else if(!cleared)
                    {
                        cleared=true;capture(EvidencePath("cleared-site.png"));
                        log.WriteLine($"CLEARED game={world.Facilities.SimulatedSeconds:F2} work={site.WorkDone:F2}");
                    }
                    if(film&&!delivered&&site.Delivered.Total>0)
                    {
                        delivered=true;host.SetSimulationSpeed(1);
                        capture(EvidencePath("delivered-materials.png"));
                        log.WriteLine($"DELIVERED game={world.Facilities.SimulatedSeconds:F2} work={site.WorkDone:F2} units={site.Delivered.Total}; construction filmed at 1x");
                    }
                    if(film&&!building&&site.WorkDone>0)
                    {
                        building=true;capture(EvidencePath("construction-started.png"));
                        log.WriteLine($"BUILDING game={world.Facilities.SimulatedSeconds:F2} work={site.WorkDone:F2}");
                    }
                    if(film&&Time.realtimeSinceStartupAsDouble>=next)
                    {
                        double real=Time.realtimeSinceStartupAsDouble-start;
                        capture(Path.Combine(folder,$"frame-{frame:D5}.png"));
                        timing.WriteLine($"{frame},{real:F6},{world.Facilities.SimulatedSeconds:F4},{(treesRemain?"clearing":site.WorkDone>0?"building":"hauling")}");
                        frame++;next=start+real+.05;
                    }
                    yield return null;
                }
                Assert.That(world.Facilities.TryGetSnapshot(farm,out _),Is.True,"resident must complete construction after clearing");
                Assert.That(cleared,Is.True);
                if(film)Assert.That(delivered&&building,Is.True,"capture material delivery and real construction separately");
                for(int i=0;i<8;i++)yield return null;
                capture(EvidencePath("built-planter.png"));
                if(film)
                {
                    capture(Path.Combine(folder,$"frame-{frame:D5}.png"));
                    timing.WriteLine($"{frame},{Time.realtimeSinceStartupAsDouble-start:F6},{world.Facilities.SimulatedSeconds:F4},complete");
                }
                int completionRecords=0;
                foreach(string id in people)
                    foreach(var entry in world.Residents.GetRecentActivity(id))
                    {
                        log.WriteLine("JOURNAL "+id+": "+entry.KindId+" "+entry.Description+" count="+entry.Count);
                        if(entry.Description.Contains("시설 건설 완료"))completionRecords+=entry.Count;
                    }
                Assert.That(completionRecords,Is.EqualTo(1),"one completed building produces one resident journal event");
                log.WriteLine($"PASS blueprint -> automatic harvest -> material delivery -> construction; game={world.Facilities.SimulatedSeconds:F2}, frames={frame+1}");
            }
            finally { host.SetSimulationSpeed(0); }
        }
    }
}
