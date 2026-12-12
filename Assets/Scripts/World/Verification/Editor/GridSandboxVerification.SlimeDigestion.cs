using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureSlimeDigestion(GridWorld world,Camera camera,Action<string> capture,string[] people,string slime)
        {
            // Explicit recording setup: one hungry resident, food already stocked at the actual table.
            var saved=GridWorldPersistence.Capture(world);
            foreach(var resident in saved.residents.actors)
                foreach(var need in resident.needs)need.value=resident.id==slime&&need.id=="need:hunger"?.08:.95;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out world,out var error),Is.True,error);
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            CharacterAppearanceVisualVerification.VerifyDigestionProfiles(world,slime,people.First(id=>id!=slime),EvidencePath("digestion-profiles.txt"));
            Assert.That(world.Facilities.TryDepositItem("demo-commons","survival:preserved_food",2),Is.True);
            foreach(string id in people)if(id!=slime)
                Assert.That(world.CharacterOrderCommands.TrySetDrafted(id,true,out var hold),Is.True,hold);
            string shirt=world.EquipmentQuery.ReadLoadout(slime).Single(i=>i.Definition.Id=="gear:shirt").Instance;
            string trousers=world.EquipmentQuery.ReadLoadout(slime).Single(i=>i.Definition.Id=="gear:trousers").Instance;
            int events=0;Action<string,string,int> consumed=(id,item,units)=>{if(id==slime)events++;};
            world.Residents.MealConsumed+=consumed;
            using var report=new StreamWriter(EvidencePath("digestion.txt")){AutoFlush=true};
            using var trace=new StreamWriter(EvidencePath("digestion.tsv")){AutoFlush=true};
            trace.WriteLine("frame\trealtime\tgameTime\tcovered\tmealEvents");
            var view=host.GetComponentInChildren<GridFacilityView>();
            try
            {
                world.Residents.TryRead(slime,out var before);int priorMeals=before.Meals;
                host.SetSimulationSpeed(1);
                bool cancelled=false;double deadline=Time.realtimeSinceStartupAsDouble+60;
                while(events==0)
                {
                    Assert.That(Time.realtimeSinceStartupAsDouble,Is.LessThan(deadline),"Actual meal did not complete");
                    world.Residents.TryRead(slime,out var person);
                    world.Construction.Workforce.TryReadWorker(slime,out var worker);
                    var at=view.GetDisplayedWorkerPosition(worker,Array.IndexOf(people,slime));
                    camera.orthographicSize=1.55f;camera.transform.position=new Vector3(at.x,at.y+.65f,camera.transform.position.z);
                    if(!cancelled&&person.EatingStockedMeal&&person.StockedMealProgress>.25)
                    {
                        capture(EvidencePath("eating-before-cancel.png"));
                        Assert.That(world.CharacterOrderCommands.TrySetDrafted(slime,true,out var why),Is.True,why);
                        yield return null;
                        Assert.That(events,Is.Zero,"Cancelled meal produces no digestion");
                        world.Residents.TryRead(slime,out var interrupted);Assert.That(interrupted.Meals,Is.EqualTo(priorMeals));
                        cancelled=true;
                        Assert.That(world.CharacterOrderCommands.TrySetDrafted(slime,false,out why),Is.True,why);
                    }
                    yield return null;
                }
                Assert.That(cancelled,Is.True);Assert.That(events,Is.EqualTo(1));
                world.Residents.TryRead(slime,out var ate);Assert.That(ate.Meals,Is.EqualTo(priorMeals+1));
                report.WriteLine("PASS actual table serving: cancelled attempt emits zero events; restarted meal consumes and emits once.");
                Assert.That(world.CharacterOrderCommands.TrySetDrafted(slime,true,out var reason),Is.True,reason);
                for(int i=0;i<12;i++)yield return null;
                world.Construction.Workforce.TryReadWorker(slime,out var standing);
                var feet=view.GetDisplayedWorkerPosition(standing,Array.IndexOf(people,slime));
                camera.transform.position=new Vector3(feet.x,feet.y+.65f,camera.transform.position.z);
                int covered=CharacterAppearanceVisualVerification.CountVisibleStomach(world,slime);
                capture(EvidencePath("covered.png"));
                double began=Time.realtimeSinceStartupAsDouble;
                for(int frame=0;frame<540;frame++)
                {
                    while(Time.realtimeSinceStartupAsDouble<began+frame*.05)yield return null;
                    if(frame==60)
                    {
                        Assert.That(world.Equipment.TryUnequip(slime,shirt,out reason),Is.True,reason);
                        int shirtOnly=CharacterAppearanceVisualVerification.CountVisibleStomach(world,slime);
                        Assert.That(world.Equipment.TryUnequip(slime,trousers,out reason),Is.True,reason);
                        int exposed=CharacterAppearanceVisualVerification.CountVisibleStomach(world,slime);
                        Assert.That(exposed,Is.GreaterThan(covered+10),"Actual garment masks the stomach");
                        report.WriteLine($"PASS clothing visibility covered={covered}, shirtOnly={shirtOnly}, exposed={exposed}; shirt and high-waisted trousers are in the actual bag, underwear and shoes remain worn.");
                    }
                    world.Construction.Workforce.TryReadWorker(slime,out var held);
                    Assert.That(Vector3.Distance(feet,view.GetDisplayedWorkerPosition(held,Array.IndexOf(people,slime))),Is.LessThan(.01f));
                    capture(EvidencePath("frames/"+frame.ToString("D4")+".png"));
                    trace.WriteLine($"{frame}\t{Time.realtimeSinceStartupAsDouble:R}\t{world.Facilities.SimulatedSeconds:R}\t{frame<60}\t{events}");
                    yield return null;
                }
                Assert.That(events,Is.EqualTo(1),"No repeat while standing or removing clothes");
                var history=world.Residents.GetRecentActivity(slime);
                File.WriteAllLines(EvidencePath("meal-journal.txt"),history.Select(e=>e.KindId+" / "+e.Count+" / "+e.Description));
                report.WriteLine("PASS 27sec at1x/20fps, fixed feet/camera, actual meal event once; digestion expires at24sec. Transient visuals are not saved.");
            }
            finally{world.Residents.MealConsumed-=consumed;host.SetSimulationSpeed(0);}
        }
    }
}
