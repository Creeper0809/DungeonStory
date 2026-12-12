using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Runtime;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static void AuthorLivingDetailContent()
        {
            var water=AssetDatabase.LoadAssetAtPath<WorldSymbolProfileSO>("Assets/Settings/World/SandboxContent/Water symbol.asset");
            Assert.That(water,Is.Not.Null);
            using(var edit=new SerializedObject(water))
            { edit.FindProperty("shape").enumValueIndex=(int)WorldSymbolShape.Bucket; edit.FindProperty("cargoUnitsAtFull").intValue=8;edit.ApplyModifiedPropertiesWithoutUndo(); }
            AssetDatabase.SaveAssets();
        }
        private static IEnumerator CaptureLivingDetails(GridWorld world,Camera camera,Action<string> capture,string metal,string cloth)
        {
            using var report=new StreamWriter(EvidencePath("living-details.txt"));
            using var trace=new StreamWriter(EvidencePath("living-details.tsv"));
            bool firstCookAssigned=false; int peakDiners=0, peakPlates=0;
            trace.WriteLine("stage\tframe\trealtime\tgameSeconds\tactorX\tbag\tdiners\tplateVertices");
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            string reason;
            IEnumerator film;
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_LIVING_DETAILS_DINING_ONLY")!="1")
            {
            View(8,10,3.1f);
            // Real weather, ordinary move orders, an initially dry resident sheltered by a roof.
            var saved=GridWorldPersistence.Capture(world);
            saved.calendar.elapsedSeconds=100;
            saved.weather=SavedWeatherProfile.Capture(new WeatherDefinition(73,1440,1440,1440,1,1,1,1));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var restored,out reason),Is.True,reason);
            world=restored;host.ReplaceWorld(world,host.Coordinates);
            host.SetEnvironmentInputs(new EnvironmentStepInputs(20,70));
            host.SetSimulationSpeed(1);
            double warm=Time.realtimeSinceStartupAsDouble+2;
            while(Time.realtimeSinceStartupAsDouble<warm)yield return null;
            Assert.That(world.Weather.Kind,Is.EqualTo(WeatherKind.Rain));
            Assert.That(world.CharacterOrderCommands.TryIssue(cloth,new OrderTarget("tactics","13:9","move"),out reason),Is.True,reason);
            film=Film("wet-walk",9);while(film.MoveNext())yield return film.Current;
            host.SetSimulationSpeed(0);
            Assert.That(world.Construction.Workforce.TryReadWorker(cloth,out var walker)&&walker.Cell.X==13,Is.True,"Actual indoor arrival");
            capture(EvidencePath("wet-indoor.png"));
            report.WriteLine("PASS actual rain and move through doorway into roofed room; wet footprints are cosmetic, no water created.");report.Flush();

            saved=GridWorldPersistence.Capture(world);saved.calendar.elapsedSeconds=400;
            saved.weather=SavedWeatherProfile.Capture(new WeatherDefinition(73,1440,1440,1440,1,0,1,1));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out restored,out reason),Is.True,reason);
            world=restored;host.ReplaceWorld(world,host.Coordinates);
            View(8,10,2.8f);
            host.SetEnvironmentInputs(new EnvironmentStepInputs(20,70,new[]{new EnvironmentSource(new CellCoord(9,10),EnvironmentChannels.Light,100,6)}));
            host.SetSimulationSpeed(1);
            int openVertices=0,closedVertices=0;
            foreach(bool open in new[]{false,true,false})
            {
                Assert.That(world.TryChangeBoundaries(new[]{new BoundaryEdit(new BoundaryCoord(8,9,BoundaryAxis.Vertical),new CellBoundary(open?BoundaryKind.OpenDoor:BoundaryKind.ClosedDoor))},out _,out var failure),Is.True,failure.ToString());
                film=Film(open?"door-open":"door-closed",2);while(film.MoveNext())yield return film.Current;
                capture(EvidencePath(open?"light-open.png":"light-closed.png"));
                int count=host.GetComponentsInChildren<MeshFilter>().First(m=>m.name=="Doorway floor light").sharedMesh.vertexCount;
                if(open)openVertices=count;else closedVertices=count;
            }
            Assert.That(openVertices,Is.GreaterThan(closedVertices));Assert.That(closedVertices,Is.GreaterThan(0));
            report.WriteLine($"PASS real lit interior + night door boundary: open={openVertices} closed={closedVertices} vertices. Light supplied through normal environment source contract.");report.Flush();
            host.SetSimulationSpeed(0);
            Assert.That(world.TryChangeBoundaries(new[]{new BoundaryEdit(new BoundaryCoord(8,9,BoundaryAxis.Vertical),new CellBoundary(BoundaryKind.OpenDoor))},out _,out _),Is.True);

            // Existing stock, booking and ordinary directed ground hauling transfer ownership.
            saved=GridWorldPersistence.Capture(world);saved.calendar.elapsedSeconds=100;
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out restored,out reason),Is.True,reason);
            world=restored;host.ReplaceWorld(world,host.Coordinates);host.SetEnvironmentInputs(new EnvironmentStepInputs(20,70));
            Assert.That(world.Facilities.TryPlaceForSetup("detail-storage","demo-start-storage",new CellCoord(10,9),0,out reason),Is.True,reason);
            View(9,10,4.2f);
            foreach(var load in new[]{("water",2),("water",8),("stone",2),("stone",8)})
            {
                string item=load.Item1;int units=load.Item2;
                Assert.That(world.Construction.Ground.TryDrop(new CellCoord(4,9),item,units),Is.True,item);
                string pile=DungeonStory.World.Construction.WorkforceSimulation.GroundPileKey(new CellCoord(4,9),item);
                Assert.That(world.CharacterOrderCommands.TrySetDrafted(metal,false,out reason),Is.True,reason);
                Assert.That(world.CharacterOrderCommands.TryIssue(metal,new OrderTarget("ground",pile),out reason),Is.True,reason);
                host.SetSimulationSpeed(1);
                film=Film("cargo-"+item+"-"+units,14);while(film.MoveNext())yield return film.Current;
                host.SetSimulationSpeed(0);
                Assert.That(world.Facilities.TryGetSnapshot("detail-storage",out var stock)&&stock.Inventory.Count(item)==(units==2?2:10),Is.True,"Cargo must arrive "+item);
                Assert.That(world.Construction.Workforce.TryReadWorker(metal,out var carrier)&&carrier.Bag.Count(item)==0,Is.True);
                capture(EvidencePath("deposited-"+item+"-"+units+".png"));
            }
            report.WriteLine("PASS actual ground→bag→storage transfers, water2+8 + stone2+8, bag empty after delivery.");report.Flush();
            }

            // As in the demo, cooks have real ready food/water while serving customers.
            Assert.That(world.Facilities.TryDepositItem("surface-light-table","ration-plate",8),Is.True);
            Assert.That(world.Facilities.TryDepositItem("surface-light-table","drinking-water",8),Is.True);
            // Let both residents eat from the stocked table before opening service.
            // This uses normal needs/consumption rather than overwriting hunger for the capture.
            foreach(string actor in new[]{metal,cloth})
                Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,false,out reason),Is.True,reason);
            host.SetSimulationSpeed(1);
            double mealDeadline=Time.realtimeSinceStartupAsDouble+30;
            while(!HasEaten(metal)||!HasEaten(cloth))
            {
                Assert.That(Time.realtimeSinceStartupAsDouble,Is.LessThan(mealDeadline),"Cooks must finish their real stocked meal before service");
                yield return null;
            }
            host.SetSimulationSpeed(0);
            report.WriteLine("PASS both cooks consumed real stocked meals before service.");report.Flush();
            Assert.That(world.Facilities.TryPlaceForSetup("detail-kitchen-a","restaurant-kitchen",new CellCoord(18,9),0,out reason),Is.True,reason);
            Assert.That(world.Facilities.TryPlaceForSetup("detail-kitchen-b","restaurant-kitchen",new CellCoord(22,9),0,out reason),Is.True,reason);
            foreach(var row in new[]{(metal,18),(cloth,22)})
            {
                Assert.That(world.Residents.TrySetSchedule(row.Item1,0,24,ResidentScheduleSlot.Work),Is.True);
                foreach(string work in ResidentWorkKinds.Supported)
                    Assert.That(world.Residents.TrySetWorkPriority(row.Item1,work,work==ResidentWorkKinds.Cooking?1:0),Is.True);
                Assert.That(world.CharacterOrderCommands.TrySetDrafted(row.Item1,true,out reason),Is.True,reason);
                Assert.That(world.CharacterOrderCommands.TryIssue(row.Item1,new OrderTarget("tactics",row.Item2+":9","move"),out reason),Is.True,reason);
            }
            host.SetSimulationSpeed(1);
            double approachDeadline=Time.realtimeSinceStartupAsDouble+30;
            while(!At(metal,18)||!At(cloth,22))
            {
                if(Time.realtimeSinceStartupAsDouble>=approachDeadline)
                {
                    capture(EvidencePath("dining-approach-failed.png"));
                    foreach(string actor in new[]{metal,cloth})
                    {
                        world.Construction.Workforce.TryReadWorker(actor,out var w);
                        world.CharacterOrderQuery.TryRead(actor,out var order);
                        report.WriteLine($"Approach {actor}: cell={w.Cell} bag={w.Bag.CountedTotal} order={order.State} reason={order.Reason}");
                    }
                    report.Flush();
                    Assert.Fail("Kitchen approach did not complete; see actor/order evidence.");
                }
                yield return null;
            }
            host.SetSimulationSpeed(0);
            foreach(var row in new[]{("detail-kitchen-a",metal),("detail-kitchen-b",cloth)})
            {
                if(row.Item2==cloth) Assert.That(world.CharacterOrderCommands.TrySetDrafted(row.Item2,false,out reason),Is.True,reason);
                Assert.That(world.Facilities.TryDepositItem(row.Item1,"survival:preserved_food",2),Is.True);
                Assert.That(world.Shops.TrySetMenuPrice(row.Item1,"ration-plate",3),Is.True);
                if(row.Item2==cloth) Assert.That(world.Shops.TryAssignCook(row.Item1,row.Item2),Is.True,row.Item1);
                Assert.That(world.Shops.TryAdmitDiner(new CellCoord(15,9),10,row.Item1,"ration-plate"),Is.True);
            }
            foreach(var customer in world.Shops.Customers)
                Assert.That(world.TryGrantStartingEquipmentForSetup(customer.CharacterId,new[]{"equipment-item:clothing:underwear","equipment-item:clothing:shirt","equipment-item:clothing:trousers","equipment-item:clothing:shoes"}),Is.True,"Guest starting outfit");
            View(17,10,4.4f);host.SetSimulationSpeed(1);
            film=Film("dining",25);while(film.MoveNext())yield return film.Current;
            host.SetSimulationSpeed(0);capture(EvidencePath("dining-finished.png"));
            Assert.That(peakDiners,Is.EqualTo(2),"Two actual simultaneous eating orders");
            Assert.That(world.Shops.CompletedSales,Is.EqualTo(2));
            report.WriteLine($"PASS dining final sales={world.Shops.CompletedSales}, simultaneous diners={peakDiners}, max plate vertices={peakPlates}; real menu durations, deliveries and consumption.");report.Flush();

            void View(float x,float y,float size)
            { camera.orthographicSize=size;camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x,y,-10)); }
            bool At(string actor,int x)=>world.Construction.Workforce.TryReadWorker(actor,out var worker)&&worker.Cell.X==x;
            bool HasEaten(string actor)=>world.Residents.TryRead(actor,out var resident)&&resident.Meals>0;
            IEnumerator Film(string stage,double seconds)
            {
                string folder=EvidencePath(stage+"-frames");Directory.CreateDirectory(folder);
                double start=Time.realtimeSinceStartupAsDouble;
                for(int frame=0;frame<(int)(seconds*20);frame++)
                {
                    while(Time.realtimeSinceStartupAsDouble<start+frame*.05)yield return null;
                    if(stage=="dining" && !firstCookAssigned && world.Shops.TryReadCookDuty(cloth,out bool carried) && carried &&
                        world.Construction.Workforce.TryReadWorker(cloth,out var server)&&server.Cell.X<=19)
                    { Assert.That(world.CharacterOrderCommands.TrySetDrafted(metal,false,out var cookReason),Is.True,cookReason); Assert.That(world.Shops.TryAssignCook("detail-kitchen-a",metal),Is.True);firstCookAssigned=true; }
                    if(stage=="dining" && frame%20==0)
                    {
                        world.Residents.TryRead(cloth,out var chef);
                        world.Construction.Workforce.TryReadWorker(cloth,out var cw);
                        world.CharacterOrderQuery.TryRead(cloth,out var co);
                        report.WriteLine($"frame={frame} chef={cw.Cell} activity={chef.ActivityId}/{chef.Action} care={chef.SelfCareStatus} target={chef.TargetId} order={co.State}/{co.Reason} duty={world.Shops.TryReadCookDuty(cloth,out var carrying)} carried={carrying}");
                        foreach(var c in world.Shops.Customers) report.WriteLine($"  guest={c.Id} phase={c.Phase} cell={c.Cell} prepared={c.MealPrepared} table={c.TableId}");
                        report.Flush();
                    }
                    capture(Path.Combine(folder,frame.ToString("D4")+".png"));
                    world.Construction.Workforce.TryReadWorker(metal,out var a);
                    var plate=host.GetComponentsInChildren<MeshFilter>().FirstOrDefault(m=>m.name=="Dining plates");
                    int diners=world.Shops.Customers.Count(c=>c.Phase==ShopPhase.Eating);
                    peakDiners=Math.Max(peakDiners,diners);peakPlates=Math.Max(peakPlates,plate?.sharedMesh.vertexCount??0);
                    if(diners==2)capture(EvidencePath("dining-two.png"));
                    trace.WriteLine($"{stage}\t{frame}\t{Time.realtimeSinceStartupAsDouble:R}\t{world.Facilities.SimulatedSeconds:R}\t{a.Cell.X}\t{a.Bag.CountedTotal}\t{world.Shops.Customers.Count(c=>c.Phase==ShopPhase.Eating)}\t{plate?.sharedMesh.vertexCount??0}");
                    yield return null;
                }
                trace.Flush();
            }
        }
    }
}
