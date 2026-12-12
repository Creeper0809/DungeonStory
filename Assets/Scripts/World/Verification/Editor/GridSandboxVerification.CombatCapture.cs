using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Presentation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private const string CombatCaptureSession="DungeonStory.CombatCompositionCapture";
        private static IEnumerator combatCapture;
        public static void RequestCombatCompositionPlay()
        {
            RequireBatch();SessionState.SetBool(ActiveKey,false);
            SessionState.SetBool(CombatCaptureSession,true);
            SessionState.SetFloat(CombatCaptureSession+".start",(float)EditorApplication.timeSinceStartup);
            EditorSceneManager.OpenScene(ScenePath);EditorApplication.isPlaying=true;
        }
        [InitializeOnLoadMethod]
        private static void InstallCombatCaptureObserver()
        {EditorApplication.update-=ObserveCombatCapture;EditorApplication.update+=ObserveCombatCapture;}
        private static void ObserveCombatCapture()
        {
            if(!SessionState.GetBool(CombatCaptureSession,false))return;
            try
            {
                if(error!=null)throw new InvalidOperationException(error);
                if(EditorApplication.timeSinceStartup-SessionState.GetFloat(CombatCaptureSession+".start",0)>240)
                    throw new TimeoutException("Combat capture did not finish its bounded Play window.");
                if(!EditorApplication.isPlaying)return;
                if(combatCapture==null)
                {
                    host=SceneManager.GetActiveScene().GetRootGameObjects().Select(value=>value.GetComponent<GridWorldBehaviour>()).Single(value=>value!=null);
                    if(host.World==null)return;
                    combatCapture=CaptureCombatComposition();
                }
                if(combatCapture.MoveNext())return;
                SessionState.SetBool(CombatCaptureSession,false);(combatCapture as IDisposable)?.Dispose();combatCapture=null;
                Finish(true,"COMBAT_CAPTURE=PASS actual Demo weapons, invaders and authored mechanical trap effects; continuous 20fps simulation samples.");
            }
            catch(Exception failure)
            {
                SessionState.SetBool(CombatCaptureSession,false);(combatCapture as IDisposable)?.Dispose();combatCapture=null;
                Debug.LogException(failure);Finish(false,failure.ToString());
            }
        }
        private static IEnumerator CaptureCombatComposition()
        {
            const int width=34,height=10,imageWidth=1280,imageHeight=720;
            var cells=new CellData[width*height];
            for(int y=0;y<height;y++)for(int x=0;x<width;x++)cells[y*width+x]=new CellData(TerrainKind.Ground,y<2?CellArea.Blocked:CellArea.Exterior,isNaturalTerrain:y<2);
            var catalog=AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var world=catalog.CreateWorld(width,height,new CellData(TerrainKind.Ground,CellArea.Exterior),null,Array.Empty<BuilderProfileSO>(),cells,
                new NaturalEnvironmentSetup(new LiquidDefinition("water",100,20,.1),Array.Empty<LiquidCellVolume>(),Array.Empty<ResourceSiteDefinition>(),Array.Empty<ResourceSitePlacement>()));
            var floors=new List<BoundaryEdit>();
            for(int x=0;x<width;x++)floors.Add(new(new BoundaryCoord(x,2,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor)));
            Assert.That(world.TryChangeBoundaries(floors,out _,out _),Is.True);
            foreach(var row in new[]{("밀치기 장치","combat-facility:knockback",12),("기절 장치","combat-facility:stun",20)})
            {
                Assert.That(world.Facilities.TryPlaceForSetup(row.Item1,row.Item2,new CellCoord(row.Item3,2),row.Item3==12?2:0,out var problem),Is.True,problem);
                Assert.That(world.DefenseTuning.TrySetArmed(row.Item1,true,out problem),Is.True,problem);
            }
            const string defender="입구 방어병";
            Assert.That(world.Construction.Workforce.TryAdd(defender,new CellCoord(25,2),8,bodyPlanId:"body:human",
                origin:new CharacterOriginProfile(42,Array.Empty<InitialProficiency>(),defender,"beastfolk")),Is.True);
            Assert.That(world.Residents.TryEnroll(defender),Is.True);
            Assert.That(world.TryGrantStartingEquipmentForSetup(defender,new[]{"equipment-item:clothing:underwear","equipment-item:clothing:shirt","weapon:composed-bleeding"}),Is.True);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(defender,true,out var draftReason),Is.True,draftReason);
            Assert.That(world.Defense.TryEnter("combat-invader:formation-0",new CellCoord(0,2),new CellCoord(30,2)),Is.True);
            string enemy=world.Defense.ReadInvader(0).CharacterId;
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            var camera=host.WorldCamera;var previousTarget=camera.targetTexture;var previousPosition=camera.transform.position;
            float previousAspect=camera.aspect,previousSize=camera.orthographicSize;
            var target=new RenderTexture(imageWidth,imageHeight,24);Assert.That(target.Create(),Is.True);
            var pixels=new Texture2D(imageWidth,imageHeight,TextureFormat.RGBA32,false);
            var folder=EvidencePath("combat-frames");Directory.CreateDirectory(folder);
            using var trace=new StreamWriter(EvidencePath("combat-play.tsv"));
            trace.WriteLine("frame\tgame_seconds\tinvaders\ttrap_shots\ttrap_hits\tx\ty\tbleeding\tstun\tbalance\tdefender_cell\torder\treason\tenemy_health");
            bool displaced=false,status=false,ordered=false,savedBlocked=false,weaponStatus=false;float previousX=0;
            try
            {
                camera.targetTexture=target;camera.aspect=imageWidth/(float)imageHeight;camera.orthographicSize=6;
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(16,5,-10));
                for(int i=0;i<8;i++)yield return null;
                for(int frame=0;frame<480;frame++)
                {
                    world.Tick(.05,new EnvironmentStepInputs(20,70));yield return null;
                    // The real entrance owns the off-map approach. An arriving actor
                    // becomes targetable only after that approach has completed.
                    if(!ordered && world.Defense.ActiveCount>0 && world.Defense.ReadInvader(0).ArrivalOffsetX==0)
                    {
                        Assert.That(world.CharacterOrderCommands.TryIssue(defender,new OrderTarget("tactics",enemy,"attack"),out var orderReason),Is.True,orderReason);
                        ordered=true;
                    }
                    float x=0,y=0;
                    for(int a=0;a<world.Defense.ActiveCount;a++)
                    {
                        var view=world.Defense.ReadInvader(a);if(view.CharacterId!=enemy)continue;x=view.X;y=view.Y;
                        if(x-previousX>.2f)displaced=true;previousX=x;
                    }
                    var bleed=world.Bodies.ReadCombatStatus(enemy,"#combat-bleeding");var stun=world.Bodies.ReadCombatStatus(enemy,"#combat-stun");var balance=world.Bodies.ReadCombatStatus(enemy,"#combat-balance");
                    status|=bleed>0||stun>0||balance>0;
                    weaponStatus|=bleed>0;
                    world.Construction.Workforce.TryReadWorker(defender,out var defending);
                    world.CharacterOrderQuery.TryRead(defender,out var command);
                    if(!savedBlocked&&command.State==DirectedOrderState.Suspended&&!string.IsNullOrEmpty(command.Reason))
                    {
                        File.WriteAllText(EvidencePath("combat-blocked-save.json"),JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world),true));
                        world.Residents.TryRead(defender,out var resident);
                        world.Bodies.TryReadVitals(defender,out var vitals);
                        world.Bodies.TryReadAge(defender,out var age);
                        File.WriteAllText(EvidencePath("combat-blocked-state.txt"),$"frame={frame}; actor={defender}; age={age.Years}/{age.Stage}; autonomy={defending.Autonomy}; paused={defending.Paused}; action={resident.Action}; care={resident.SelfCareStatus}; evacuating={resident.Evacuating}; downed={vitals.IsDowned}; conscious={vitals.IsConscious}; blood={vitals.BloodLoss}; reason={command.Reason}");
                        savedBlocked=true;
                    }
                    double health=DungeonStory.Tests.WorldContracts.TacticalControlTests.BodyHealth(world,enemy);
                    trace.WriteLine(FormattableString.Invariant($"{frame}\t{(frame+1)*.05:R}\t{world.Defense.ActiveCount}\t{world.Defense.Shots}\t{world.Defense.Hits}\t{x:R}\t{y:R}\t{bleed:R}\t{stun:R}\t{balance:R}\t{defending.Cell}\t{command.State}\t{command.Reason}\t{health:R}"));
                    camera.Render();var active=RenderTexture.active;
                    try {RenderTexture.active=target;pixels.ReadPixels(new Rect(0,0,imageWidth,imageHeight),0,0,false);pixels.Apply(false);File.WriteAllBytes(Path.Combine(folder,frame.ToString("D4",CultureInfo.InvariantCulture)+".png"),pixels.EncodeToPNG());}
                    finally {RenderTexture.active=active;}
                }
                Assert.That(world.Defense.Shots,Is.GreaterThan(0),"The actual mechanical trap must fire.");
                Assert.That(ordered,Is.True,"The invader must complete its actual off-map entrance.");
                Assert.That(status,Is.True,"A real weapon/trap event must reach body combat status.");
                Assert.That(weaponStatus,Is.True,"The defender must actually land the authored bleeding weapon in this battle.");
                File.WriteAllText(EvidencePath("combat-play-checks.txt"),"PASS real Demo catalog combat; trap shots="+world.Defense.Shots+"; status observed="+status+"; forward motion="+displaced+"; frame step .05 s; encode at 20 fps.\n");
            }
            finally
            {
                camera.targetTexture=previousTarget;camera.aspect=previousAspect;camera.orthographicSize=previousSize;camera.transform.position=previousPosition;
                target.Release();UnityEngine.Object.DestroyImmediate(target);UnityEngine.Object.DestroyImmediate(pixels);
            }
            var trapdoor=CaptureCombatTrapdoor();
            try { while(trapdoor.MoveNext())yield return trapdoor.Current; }
            finally { (trapdoor as IDisposable)?.Dispose(); }
            var siege=CaptureCombatSiege();
            try { while(siege.MoveNext())yield return siege.Current; }
            finally { (siege as IDisposable)?.Dispose(); }
        }

        private static IEnumerator CaptureCombatSiege()
        {
            var world=DungeonStory.Tests.WorldContracts.RaidSupplyWorldContractTests.Create(out var origin,7,sharedDelivery:true);
            for(int i=0;i<2400&&world.Defense.Entered==0;i++)world.Tick(.1,new EnvironmentStepInputs(20,70));
            Assert.That(world.Defense.Entered,Is.GreaterThan(0),"The real supplied formation must arrive from its source.");
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            var camera=host.WorldCamera;var oldTarget=camera.targetTexture;var oldPosition=camera.transform.position;
            float oldAspect=camera.aspect,oldSize=camera.orthographicSize;
            var target=new RenderTexture(1280,720,24);Assert.That(target.Create(),Is.True);
            var pixels=new Texture2D(1280,720,TextureFormat.RGBA32,false);
            string folder=EvidencePath("siege-frames");Directory.CreateDirectory(folder);
            bool restored=false,deliveryRestored=false,crossed=false,built=false;
            using var trace=new StreamWriter(EvidencePath("siege-play.tsv"));trace.WriteLine("frame\tactor\tx\ty\tdeck\trestored\tdeliveryItem\tdeliveryUnits");
            try
            {
                camera.targetTexture=target;camera.aspect=1280f/720;camera.orthographicSize=7;
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(12,6,-10));
                for(int i=0;i<8;i++)yield return null;
                for(int frame=0;frame<960;frame++)
                {
                    world.Tick(.05,new EnvironmentStepInputs(20,70));yield return null;
                    if((!restored||!deliveryRestored)&&frame%5==0)
                    {
                        var data=GridWorldPersistence.CaptureForSceneReload(world);
                        bool pendingDelivery=!deliveryRestored&&data.siegeWorks.Any(row=>row.deliveries.Length>0);
                        bool pendingWork=!restored&&data.siegeWorks.Any(row=>!row.completed&&row.work>0);
                        if(pendingDelivery||pendingWork)
                        {
                            string json=JsonUtility.ToJson(data);File.WriteAllText(EvidencePath(pendingDelivery?"siege-middelivery.json":"siege-midwork.json"),json);
                            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(json),world,out var loaded,out var error),Is.True,error);
                            world=loaded;host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
                            if(pendingDelivery)deliveryRestored=true;if(pendingWork)restored=true;
                        }
                    }
                    bool deck=world.Grid.GetBoundary(new BoundaryCoord(11,7,BoundaryAxis.Horizontal)).Kind==BoundaryKind.Floor;built|=deck;
                    for(int i=0;i<world.Defense.ActiveCount;i++)
                    {
                        var actor=world.Defense.ReadInvader(i);crossed|=built&&actor.X>13;
                        world.Defense.TryReadSiegeDelivery(actor.CharacterId,out var delivery);
                        trace.WriteLine(FormattableString.Invariant($"{frame}\t{actor.CharacterId}\t{actor.X:R}\t{actor.Y:R}\t{deck}\t{restored}\t{delivery.Item}\t{delivery.Units}"));
                    }
                    camera.Render();var active=RenderTexture.active;
                    try{RenderTexture.active=target;pixels.ReadPixels(new Rect(0,0,1280,720),0,0,false);pixels.Apply(false);File.WriteAllBytes(Path.Combine(folder,frame.ToString("D4",CultureInfo.InvariantCulture)+".png"),pixels.EncodeToPNG());}
                    finally{RenderTexture.active=active;}
                }
                Assert.That(restored,Is.True,"The supplied engineer must resume actual unfinished construction after JSON restore.");
                Assert.That(deliveryRestored,Is.True,"A separate carrier must resume its actual reserved delivery after JSON restore.");
                Assert.That(built,Is.True);Assert.That(crossed,Is.True,"The completed deck must support the actual formation crossing.");
                File.WriteAllText(EvidencePath("siege-play-checks.txt"),"PASS real origin "+origin+" preparation, split finite supplies, separate carrier movement/delivery, middelivery and midwork JSON, actual deck and crossing.\n");
            }
            finally
            {
                camera.targetTexture=oldTarget;camera.aspect=oldAspect;camera.orthographicSize=oldSize;camera.transform.position=oldPosition;
                target.Release();UnityEngine.Object.DestroyImmediate(target);UnityEngine.Object.DestroyImmediate(pixels);
            }
        }

        private static IEnumerator CaptureCombatTrapdoor()
        {
            const int width=28,height=12,upper=7;
            var cells=new CellData[width*height];
            for(int y=0;y<height;y++)for(int x=0;x<width;x++)
            {
                bool shaft=x>=11&&x<=15;
                bool solid=y==0||y<upper&&!shaft;
                cells[y*width+x]=new CellData(TerrainKind.Ground,solid?CellArea.Blocked:y<upper?CellArea.Interior:CellArea.Exterior,isNaturalTerrain:y<upper);
            }
            var catalog=AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var world=catalog.CreateWorld(width,height,new CellData(TerrainKind.Ground,CellArea.Exterior),null,Array.Empty<BuilderProfileSO>(),cells,
                new NaturalEnvironmentSetup(new LiquidDefinition("water",100,20,.1),Array.Empty<LiquidCellVolume>(),Array.Empty<ResourceSiteDefinition>(),Array.Empty<ResourceSitePlacement>()));
            var hatch=new BoundaryCoord(13,upper,BoundaryAxis.Horizontal);
            var definition=world.Construction.BoundaryDefinitions.Single(value=>value.Id=="boundary:combat-trapdoor");
            var boundaries=new List<BoundaryEdit>();
            for(int x=0;x<width;x++)boundaries.Add(new(new BoundaryCoord(x,upper,BoundaryAxis.Horizontal),
                x==13?new CellBoundary(BoundaryKind.ClosedDoor,profile:definition.Profile):new CellBoundary(BoundaryKind.Floor)));
            for(int x=11;x<=15;x++)boundaries.Add(new(new BoundaryCoord(x,1,BoundaryAxis.Horizontal),new CellBoundary(BoundaryKind.Floor)));
            Assert.That(world.TryChangeBoundaries(boundaries,out _,out var reason),Is.True,reason.ToString());
            Assert.That(world.Facilities.TryPlaceForSetup("활판문 작동기","combat-facility:trapdoor",new CellCoord(14,upper),0,out var placement),Is.True,placement);
            Assert.That(world.Grid.CanChangeBoundaries(new[]{new BoundaryEdit(hatch,world.Grid.GetBoundary(hatch).WithDoorOpen(true))},out var operationFailure),Is.True,
                "The stable-rim actuator must allow the real hatch to remove support: "+operationFailure);
            Assert.That(world.DefenseTuning.TrySetArmed("활판문 작동기",true,out var armed),Is.True,armed);
            var core=world.Facilities.Definitions.Single(value=>value.Id=="dungeon-core");
            Assert.That(world.Facilities.TryPlaceForSetup("trapdoor-raid-core",core.Id,new CellCoord(24,upper),0,out placement),Is.True,placement);
            var torchAsset=AssetDatabase.LoadAssetAtPath<FacilityBlueprintSO>("Assets/Settings/World/Demo/CaveTorch/Cave torch.asset");
            Assert.That(torchAsset,Is.Not.Null);
            var torch=world.Facilities.Definitions.Single(value=>value.Id==torchAsset.Id);
            Assert.That(world.Facilities.TryPlaceForSetup("trapdoor-landing-torch",torch.Id,new CellCoord(11,1),0,out placement),Is.True,placement);
            Assert.That(world.Defense.TryAnnounceRaid("core-siege","trapdoor-raid-core",out var notice),Is.True);
            Assert.That(world.Defense.TrySendRaider(notice,"combat-invader:formation-0",new CellCoord(0,upper)),Is.True);
            string actor=world.Defense.ReadInvader(0).CharacterId;
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            var camera=host.WorldCamera;var previousTarget=camera.targetTexture;var previousPosition=camera.transform.position;
            float previousAspect=camera.aspect,previousSize=camera.orthographicSize;
            var target=new RenderTexture(1280,720,24);Assert.That(target.Create(),Is.True);
            var pixels=new Texture2D(1280,720,TextureFormat.RGBA32,false);
            var folder=EvidencePath("trapdoor-frames");Directory.CreateDirectory(folder);
            bool opened=false,restored=false,closed=false;double lowest=upper;
            using var trace=new StreamWriter(EvidencePath("trapdoor-play.tsv"));trace.WriteLine("frame\tx\ty\topen\trestored\tpresent\tactivity\ttarget\treadiness\tdown\tarrival\tarmed\tcooldown\ttrapReason");
            try
            {
                camera.targetTexture=target;camera.aspect=1280f/720;camera.orthographicSize=7;
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(13,6,-10));
                for(int i=0;i<8;i++)yield return null;
                for(int frame=0;frame<400;frame++)
                {
                    world.Tick(.05,new EnvironmentStepInputs(20,70));yield return null;
                    bool open=world.Grid.GetBoundary(hatch).Kind==BoundaryKind.OpenDoor;opened|=open;
                    if(opened&&!open)closed=true;
                    double x=double.NaN,y=double.NaN,readiness=double.NaN,arrival=double.NaN;bool present=false,down=false;string activity="absent",targetId="";
                    for(int i=0;i<world.Defense.ActiveCount;i++)
                    {
                        var invader=world.Defense.ReadInvader(i);if(invader.CharacterId!=actor)continue;
                        present=true;x=invader.X;y=invader.Y;activity=invader.Activity.ToString();targetId=invader.TargetId;readiness=invader.Readiness;down=invader.IsDowned;arrival=invader.ArrivalOffsetX;break;
                    }
                    if(world.Defense.TryReadMotion(actor,out var motion)&&motion.Active){x=motion.X;y=motion.Y;}
                    if(present)lowest=Math.Min(lowest,y);
                    if(!restored&&y<upper-.5&&y>2)
                    {
                        string json=JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world));
                        File.WriteAllText(EvidencePath("trapdoor-falling-save.json"),json);
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(json),world,out var loaded,out var restoreReason),Is.True,restoreReason);
                        world=loaded;host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);restored=true;
                    }
                    var trapState=world.DefenseTuning.Read("활판문 작동기");
                    trace.WriteLine(FormattableString.Invariant($"{frame}\t{x:R}\t{y:R}\t{open}\t{restored}\t{present}\t{activity}\t{targetId}\t{readiness:R}\t{down}\t{arrival:R}\t{trapState.Armed}\t{trapState.Cooldown:R}\t{trapState.Reason}"));
                    camera.Render();var active=RenderTexture.active;
                    try{RenderTexture.active=target;pixels.ReadPixels(new Rect(0,0,1280,720),0,0,false);pixels.Apply(false);File.WriteAllBytes(Path.Combine(folder,frame.ToString("D4",CultureInfo.InvariantCulture)+".png"),pixels.EncodeToPNG());}
                    finally{RenderTexture.active=active;}
                }
                Assert.That(opened,Is.True,"The actual trapdoor must open.");
                Assert.That(restored,Is.True,"Save and restore must run during actual falling.");
                Assert.That(lowest,Is.LessThanOrEqualTo(1.05));
                Assert.That(closed,Is.True,"The trapdoor must rearm after the body clears its boundary.");
                File.WriteAllText(EvidencePath("trapdoor-play-checks.txt"),"PASS actual trapdoor opens, body falls, JSON restores the in-flight state, body lands and mechanism closes.\n");
            }
            finally
            {
                camera.targetTexture=previousTarget;camera.aspect=previousAspect;camera.orthographicSize=previousSize;camera.transform.position=previousPosition;
                target.Release();UnityEngine.Object.DestroyImmediate(target);UnityEngine.Object.DestroyImmediate(pixels);
            }
        }
    }
}
