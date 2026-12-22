using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CapturePersonalCare(GridWorld world,Camera camera,Action<string> capture,string hauler,string patient)
        {
            DungeonStory.Tests.WorldContracts.SplintContractTests.Verify();
            DungeonStory.Tests.WorldContracts.SplintMedicalContractTests.Verify();
            DungeonStory.Tests.WorldContracts.PersonalBedsideContractTests.Verify();
            using var report=new StreamWriter(EvidencePath("personal-care.txt"));
            report.WriteLine("PASS public splint, medical material/cancel/JSON restore and personal bedside contracts.");report.Flush();
            const string bed="personal-bed",stock="personal-store",doctor="부목 처치 담당",item="item:bedside-keepsake",slot="leg:left";
            Assert.That(world.Facilities.TryPlaceForSetup(bed,"bed",new CellCoord(9,9),0,out var reason),Is.True,reason);
            Assert.That(world.Facilities.TryPlaceForSetup(stock,"demo-start-storage",new CellCoord(3,9),0,out reason),Is.True,reason);
            Assert.That(world.Residents.TryAssignSleepingPlace(patient,bed,out reason),Is.True,reason);
            Assert.That(world.Facilities.TryDepositItem(stock,item,1),Is.True);
            Assert.That(world.TryRequestPersonalBedsideItem(patient,"keepsake-1",item,out reason),Is.True,reason);
            Assert.That(world.Facilities.ReadAttachments(bed)[0].AppliedItem,Is.Null);
            Assert.That(world.Construction.Workforce.TryAdd(doctor,new CellCoord(6,9),4,bodyPlanId:"body:human"),Is.True);
            Assert.That(world.TryGrantStartingEquipmentForSetup(doctor,new[]{"equipment-item:clothing:underwear","equipment-item:clothing:shirt"}),Is.True);
            Assert.That(world.Construction.TryAddSupply("splint-supply",new CellCoord(5,9),4,out reason),Is.True,reason);
            Assert.That(world.Construction.TryDepositSupply("splint-supply","item:splint",1),Is.True);
            Assert.That(world.Bodies.TryInjure(patient,slot,25),Is.True);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(patient,false,out reason),Is.True,reason);
            Assert.That(world.Medicine.TryStart("treatment:fit-splint",doctor,patient,slot,"splint-supply",out reason),Is.True,reason);
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            camera.orthographicSize=3.2f;camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(8,10.1f,-10));
            for(int i=0;i<5;i++)yield return null;
            capture(EvidencePath("personal-before.png"));
            world.Tick(.3,new EnvironmentStepInputs(20,70));
            var saved=GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out var restored,out reason),Is.True,reason);
            world=restored;host.ReplaceWorld(world,host.Coordinates);
            Assert.That(world.Medicine.TryRead(patient,out _),Is.True);
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(hauler,false,out reason),Is.True,reason);
            foreach(var work in ResidentWorkKinds.Supported)
                Assert.That(world.Residents.TrySetWorkPriority(hauler,work,work==ResidentWorkKinds.Hauling?1:0),Is.True);
            host.SetSimulationSpeed(1);
            string frames=EvidencePath("personal-frames");Directory.CreateDirectory(frames);
            using var trace=new StreamWriter(EvidencePath("personal-frames.tsv"));trace.WriteLine("frame\trealtime\tsplinted\tinstalled");
            double start=Time.realtimeSinceStartupAsDouble;
            bool fitted=false,installed=false;int appliedAt=-1;
            for(int frame=0;frame<320;frame++)
            {
                while(Time.realtimeSinceStartupAsDouble<start+frame*.05)yield return null;
                Assert.That(world.Bodies.TryReadPart(patient,slot,out var part),Is.True);
                fitted|=part.Splinted;
                bool applied=world.Facilities.ReadAttachments(bed)[0].AppliedItem==item;
                if(applied&&!installed){installed=true;appliedAt=frame;}
                if(fitted && !world.Medicine.TryRead(patient,out _) && frame<120)
                    world.CharacterOrderCommands.TrySetDrafted(patient,true,out _);
                capture(Path.Combine(frames,frame.ToString("D4")+".png"));
                trace.WriteLine($"{frame}\t{Time.realtimeSinceStartupAsDouble:R}\t{part.Splinted}\t{applied}");
            }
            host.SetSimulationSpeed(0);
            Assert.That(fitted,Is.True,"Real treatment must finish.");
            Assert.That(installed,Is.True,"Resident must carry the real keepsake from storage to the assigned bed.");
            Assert.That(world.Construction.SupplySnapshots.Single(s=>s.Id=="splint-supply").Inventory.Count("item:splint"),Is.Zero);
            Assert.That(world.Facilities.TryWithdrawItem(bed,item,1),Is.False,"Installed keepsake holds the actual unit.");
            capture(EvidencePath("personal-installed.png"));
            report.WriteLine($"PASS live material treatment and autonomous hauling, first installed frame={appliedAt}; 320 actual Unity frames.");report.Flush();
            saved=GridWorldPersistence.CaptureForSceneReload(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,world,out restored,out reason),Is.True,reason);
            world=restored;host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            Assert.That(world.Bodies.TryReadPart(patient,slot,out var after)&&after.Splinted,Is.True);
            Assert.That(world.Facilities.ReadAttachments(bed)[0].Requester,Is.EqualTo(patient));
            Assert.That(world.Facilities.ReadAttachments(bed)[0].AppliedItem,Is.EqualTo(item));
            camera.orthographicSize=2.1f;camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(8.6f,9.8f,-10));
            for(int i=0;i<6;i++)yield return null;
            capture(EvidencePath("personal-restored-close.png"));
            var root=host.GetComponent<UIDocument>().rootVisualElement;
            Submit(root.Q<Button>("colonist-"+patient));
            for(int i=0;i<3;i++)yield return null;
            Submit(root.Q<Button>("inspect-tab-health"));
            for(int i=0;i<4;i++)yield return null;
            capture(EvidencePath("personal-health.png"));
            Submit(root.Q<Button>("inspect-tab-social"));root.Q<Foldout>("resident-sleep").value=true;
            for(int i=0;i<4;i++)yield return null;
            capture(EvidencePath("personal-bedside-ui.png"));
            Assert.That(root.Q("resident-bedside-keepsakes"), Is.Null);
            Assert.That(world.Residents.TryAssignSleepingPlace(patient, null, out reason), Is.True, reason);
            Assert.That(world.Facilities.ReadAttachments(bed)[0].AppliedItem, Is.Null, "Unassigning releases the installed item.");
            for(int i=0;i<4;i++)yield return null;
            capture(EvidencePath("personal-removed.png"));
            Assert.That(world.Facilities.TryWithdrawItem(bed,item,1),Is.True,"Removal must release the same unit.");
            Assert.That(world.Facilities.TryWithdrawItem(bed,item,1),Is.False,"Removal cannot duplicate the unit.");
            report.WriteLine("PASS actual installed/splinted JSON restore and same physical item release; treatment and personal installation logs tested for once-only behavior.");
            void Submit(Button button)
            { Assert.That(button,Is.Not.Null);using var e=NavigationSubmitEvent.GetPooled();e.target=button;button.SendEvent(e); }
        }
    }
}
