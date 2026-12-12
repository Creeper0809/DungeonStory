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
        public static void VerifySwimmingContracts()
        {
            RequireBatch();
            CheckSwimmingContracts();
        }
        private static void CheckSwimmingContracts()
        {
            var contracts=RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.WaterNavigationContractTests))
                .Concat(RunContractFixture(typeof(DungeonStory.Tests.WorldContracts.ImmersionBodyContractTests))).ToArray();
            File.WriteAllLines(EvidencePath("swimming-contracts.txt"),contracts);
            Assert.That(contracts.All(c=>c.StartsWith("PASS ",StringComparison.Ordinal)),Is.True,string.Join("\n",contracts.Where(c=>c.StartsWith("FAIL ",StringComparison.Ordinal))));
        }
        private static IEnumerator CaptureSwimming()
        {
            CheckSwimmingContracts();
            const int width=16,height=14,imageWidth=1280,imageHeight=720;
            const string actor="수영 관찰 주민";
            var cells=new CellData[width*height];var volumes=new List<LiquidCellVolume>();
            for(int y=0;y<height;y++)for(int x=0;x<width;x++)
            {
                int ground=x>=5&&x<=9?4:7;
                cells[y*width+x]=y<=ground?new CellData(TerrainKind.Ground,CellArea.Blocked,isNaturalTerrain:true):new CellData(TerrainKind.Ground,CellArea.Exterior);
                if(y>ground&&y<=7)volumes.Add(new LiquidCellVolume(new CellCoord(x,y), "water",y==7?700:1000));
            }
            var catalog=AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var world=catalog.CreateNewGame(width,height,new CellData(TerrainKind.Ground,CellArea.Exterior),builderProfiles:Array.Empty<BuilderProfileSO>(),seed:61429,initialCells:cells,
                naturalEnvironment:new NaturalEnvironmentSetup(new LiquidDefinition("water"),volumes,Array.Empty<ResourceSiteDefinition>(),Array.Empty<ResourceSitePlacement>()));
            var start=new CellCoord(4,8);var finish=new CellCoord(10,8);
            Assert.That(world.Construction.Workforce.TryAdd(actor,start,8,bodyPlanId:"body:human",
                origin:new CharacterOriginProfile(42,Array.Empty<InitialProficiency>(),actor,"beastfolk")),Is.True);
            Assert.That(world.Residents.TryEnroll(actor),Is.True);
            Assert.That(world.TryGrantStartingEquipmentForSetup(actor,new[]{"equipment-item:clothing:underwear","equipment-item:clothing:shirt"}),Is.True);
            var setup=GridWorldPersistence.Capture(world);
            setup.calendar.elapsedSeconds=600*12+100;
            setup.weather=SavedWeatherProfile.Capture(new WeatherDefinition(73,1440,1440,1440,1,0,1,1));
            foreach(var row in setup.residents.actors)
            {
                row.schedule=Enumerable.Repeat(ResidentScheduleSlot.Leisure,24).ToArray();
                foreach(var need in row.needs)need.value=need.id=="need:fun"?.2:.95;
            }
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(setup,world,out world,out var error),Is.True,error);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,true,out var reason),Is.True,reason);
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            var camera=host.WorldCamera;var oldTarget=camera.targetTexture;var oldUi=uiTarget;
            var oldPosition=camera.transform.position;float oldSize=camera.orthographicSize,oldAspect=camera.aspect;
            var scene=new RenderTexture(imageWidth,imageHeight,24);scene.Create();
            var overlay=new RenderTexture(imageWidth,imageHeight,24);overlay.Create();
            var pixels=new Texture2D(imageWidth,imageHeight,TextureFormat.RGBA32,false);
            var uiPixels=new Texture2D(imageWidth,imageHeight,TextureFormat.RGBA32,false);
            byte[] bitmap=new byte[54+imageWidth*imageHeight*4];
            using(var writer=new BinaryWriter(new MemoryStream(bitmap)))
            {
                writer.Write((ushort)0x4d42);writer.Write(bitmap.Length);writer.Write(0);writer.Write(54);writer.Write(40);
                writer.Write(imageWidth);writer.Write(imageHeight);writer.Write((ushort)1);writer.Write((ushort)32);
                writer.Write(0);writer.Write(imageWidth*imageHeight*4);writer.Write(0);writer.Write(0);writer.Write(0);writer.Write(0);
            }
            using var report=new StreamWriter(EvidencePath("swimming.txt"));
            try
            {
                uiTarget=overlay;capturedPanel.targetTexture=overlay;camera.targetTexture=scene;
                camera.aspect=imageWidth/(float)imageHeight;camera.orthographicSize=3.2f;
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(7.5f,8,-10));
                foreach(string stage in new[]{"crossing","water-play"})
                {
                    long waterBefore=world.Liquids.TotalUnits;
                    world.Residents.TryReadNeed(actor,"need:fun",out double funBefore);
                    world.Residents.TryRead(actor,out var before);
                    if(stage=="crossing")
                        Assert.That(world.CharacterOrderCommands.TryIssue(actor,new OrderTarget("tactics",finish.X+":"+finish.Y,"move"),out reason),Is.True,reason);
                    else Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,false,out reason),Is.True,reason);
                    string folder=EvidencePath(stage+"-frames");Directory.CreateDirectory(folder);
                    using var trace=new StreamWriter(EvidencePath(stage+".tsv"));
                    trace.WriteLine("frame\twall\tgame\tx\ty\tnextX\tnextY\tfraction\taction\tfun\tswimming");
                    int frame=0;bool restored=false,played=false,sawSwim=false,sawLeaving=false,done=false;
                    double started=Time.realtimeSinceStartupAsDouble,next=started;
                    host.SetSimulationSpeed(1);
                    while(!done || frame<90)
                    {
                        Assert.That(Time.realtimeSinceStartupAsDouble-started,Is.LessThan(100),stage+" must finish real movement/activity");
                        while(Time.realtimeSinceStartupAsDouble<next)yield return null;
                        world.Construction.Workforce.TryReadWorker(actor,out var worker);
                        world.Residents.TryRead(actor,out var resident);
                        world.Residents.TryReadNeed(actor,"need:fun",out double fun);
                        bool swims=world.TryReadSwimming(actor,worker.Cell,out _,out _);sawSwim|=swims;
                        played|=resident.Action=="Water play";
                        sawLeaving|=resident.Action=="Leaving water";
                        if(!restored && (stage=="crossing"?worker.Cell==new CellCoord(7,7):resident.Action=="Water play"&&fun>funBefore+.04))
                        {
                            host.SetSimulationSpeed(0);
                            var saved=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.Capture(world)));
                            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var resumed,out error),Is.True,error);
                            resumed.Residents.TryReadNeed(actor,"need:fun",out double after);
                            Assert.That(after,Is.EqualTo(fun).Within(1e-9),"Restore cannot replay leisure reward");
                            Assert.That(resumed.Liquids.TotalUnits,Is.EqualTo(waterBefore));
                            world=resumed;host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(1);restored=true;
                        }
                        done=stage=="crossing"?worker.Cell==finish:played&&sawLeaving&&worker.Cell==finish;
                        if(frame%60==0)report.WriteLine($"{stage} {frame} {worker.Cell} {resident.Action} fun={fun} swim={swims}");
                        Capture(Path.Combine(folder,frame.ToString("D4")+".png"));
                        if(swims && frame%30==0)Capture(EvidencePath(stage+".png"));
                        trace.WriteLine(FormattableString.Invariant($"{frame}\t{Time.realtimeSinceStartupAsDouble-started:R}\t{world.Facilities.SimulatedSeconds:R}\t{worker.Cell.X}\t{worker.Cell.Y}\t{worker.NextCell?.X}\t{worker.NextCell?.Y}\t{worker.TravelFraction:R}\t{resident.Action}\t{fun:R}\t{swims}"));
                        report.Flush();frame++;next=started+frame/30d;
                        yield return null;
                    }
                    host.SetSimulationSpeed(0);
                    world.Residents.TryReadNeed(actor,"need:fun",out double funAfter);
                    world.Residents.TryRead(actor,out var completed);
                    Assert.That(sawSwim&&restored,Is.True,"Surface swimming and JSON resume must both execute");
                    Assert.That(world.Liquids.TotalUnits,Is.EqualTo(waterBefore));
                    if(stage=="crossing")
                    {Assert.That(funAfter,Is.LessThanOrEqualTo(funBefore));Assert.That(completed.PlaySessions,Is.EqualTo(before.PlaySessions));}
                    else {Assert.That(played,Is.True);Assert.That(funAfter,Is.GreaterThan(funBefore));}
                    for(int i=0;i<world.Bodies.GetIllnessCount(actor);i++)
                    {world.Bodies.TryReadIllness(actor,i,out var illness);Assert.That(illness.Id,Is.Not.EqualTo("illness:immersion"),"Surface posture preserves breathing");}
                    report.WriteLine($"PASS {stage}: actual 1x, frames={frame}, no manual ticks, JSON restored, water conserved, fun {funBefore}->{funAfter}");report.Flush();
                }
                host.SetSimulationSpeed(1);
                double cancelDeadline=Time.realtimeSinceStartupAsDouble+30;
                while(true)
                {
                    world.Residents.TryRead(actor,out var current);
                    if(current.Action=="Water play")break;
                    Assert.That(Time.realtimeSinceStartupAsDouble,Is.LessThan(cancelDeadline),"Second play must start for cancellation check");
                    yield return null;
                }
                Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,true,out reason),Is.True,reason);
                // Draft is a request; the resident's next decision prepares control and stops the old executor.
                double prepareDeadline=Time.realtimeSinceStartupAsDouble+1;
                while(true)
                {
                    world.Residents.TryRead(actor,out var current);
                    if(current.Action!="Water play")break;
                    Assert.That(Time.realtimeSinceStartupAsDouble,Is.LessThan(prepareDeadline),"Draft must promptly prepare control");
                    yield return null;
                }
                world.Residents.TryReadNeed(actor,"need:fun",out double beforeCancel);
                double cancelUntil=Time.realtimeSinceStartupAsDouble+2;
                while(Time.realtimeSinceStartupAsDouble<cancelUntil)yield return null;
                world.Residents.TryRead(actor,out var cancelled);
                world.Residents.TryReadNeed(actor,"need:fun",out double afterCancel);
                Assert.That(cancelled.Action,Is.Not.EqualTo("Water play"));
                Assert.That(afterCancel,Is.LessThanOrEqualTo(beforeCancel),"Cancelled leisure cannot keep granting fun");
                report.WriteLine($"PASS cancellation: draft interrupts active play; fun {beforeCancel}->{afterCancel}");report.Flush();
            }
            finally
            {
                host.SetSimulationSpeed(0);camera.targetTexture=oldTarget;uiTarget=oldUi;capturedPanel.targetTexture=oldUi;
                camera.transform.position=oldPosition;camera.orthographicSize=oldSize;camera.aspect=oldAspect;
                UnityEngine.Object.DestroyImmediate(pixels);UnityEngine.Object.DestroyImmediate(uiPixels);
                scene.Release();overlay.Release();UnityEngine.Object.DestroyImmediate(scene);UnityEngine.Object.DestroyImmediate(overlay);
            }
            void Capture(string path)
            {
                camera.targetTexture=scene;camera.Render();ClearDemoUiTarget();RenderOffscreenPanels();
                var previous=RenderTexture.active;
                try
                {
                    RenderTexture.active=scene;pixels.ReadPixels(new Rect(0,0,imageWidth,imageHeight),0,0,false);
                    RenderTexture.active=overlay;uiPixels.ReadPixels(new Rect(0,0,imageWidth,imageHeight),0,0,false);
                    var colors=pixels.GetRawTextureData<Color32>();var ui=uiPixels.GetRawTextureData<Color32>();
                    for(int i=0;i<colors.Length;i++)
                    {
                        var a=ui[i];var b=colors[i];int inv=255-a.a;
                        colors[i]=new Color32((byte)((a.r*a.a+b.r*inv)/255),(byte)((a.g*a.a+b.g*inv)/255),(byte)((a.b*a.a+b.b*inv)/255),255);
                    }
                    if(Path.GetFileName(Path.GetDirectoryName(path)).EndsWith("-frames",StringComparison.Ordinal))
                    {
                        for(int i=0;i<colors.Length;i++)
                        {var c=colors[i];int at=54+i*4;bitmap[at]=c.b;bitmap[at+1]=c.g;bitmap[at+2]=c.r;bitmap[at+3]=255;}
                        File.WriteAllBytes(Path.ChangeExtension(path,".bmp"),bitmap);
                    }
                    else {pixels.Apply(false);File.WriteAllBytes(path,pixels.EncodeToPNG());}
                }
                finally{RenderTexture.active=previous;}
            }
        }
    }
}
