using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Navigation;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureDoorAccess(Camera camera, Action<string> capture, string[] people)
        {
            host.SetSimulationSpeed(0);
            using var log = new StreamWriter(EvidencePath("door-access.txt")) { AutoFlush = true };
            var contracts = new DungeonStory.Tests.WorldContracts.DoorAdmissionContractTests();
            contracts.AdmissionModesAndDefaultBoundaryPreserveVisitorAndResidentRules();
            contracts.AdmissionSnapshotsCallerListAndRejectsMalformedSelections();
            contracts.ResidentPolicyClonesPreserveCapabilitiesWithoutChangingVisitorOrOtherResidents();
            contracts.OpeningAndClosingDoorPreservesAdmissionAndLegacyAccess();
            contracts.NavigationChecksAdmissionForClosedAndOpenDoorsAndInvalidatesChangedRoutes();
            log.WriteLine("PASS 5 public contracts");
            var world = host.World;
            var edge = new BoundaryCoord(36,9,BoundaryAxis.Vertical);
            Assert.That(world.Grid.GetBoundary(edge).Kind, Is.EqualTo(BoundaryKind.OpenDoor).Or.EqualTo(BoundaryKind.ClosedDoor));
            var point = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(edge.X,edge.Y+.5f,0));
            camera.orthographicSize = 4.5f;
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(35,10,-10));
            Assert.That(host.Selection.TrySelect(point), Is.True);
            host.GetComponent<GridSandboxTools>().SendMessage("Apply",host.Selection.SelectedCell.Value,SendMessageOptions.RequireReceiver);
            var ui = host.GetComponent<UIDocument>().rootVisualElement;
            var mode = ui.Q<DropdownField>("door-admission");
            for (int i=0;i<10;i++) yield return null;
            if (ui.Q<Button>("facility-tab-access") is Button access)
            {
                CheckFacilityOverview(ui);
                LocalMapGesture(access, access.worldBound.center, access.worldBound.center);
                for (int i=0;i<8;i++) yield return null;
                Assert.That(ui.Q("facility-page-access").Contains(mode), Is.True);
                Assert.That(mode.worldBound.height, Is.GreaterThan(0));
            }
            Assert.That(mode.resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None));
            var step = new TraversalStep(new CellCoord(35,9),new CellCoord(36,9));
            Assert.That(world.Construction.Workforce.TryReadTraversalPolicy(people[0],out var a),Is.True);
            Assert.That(world.Construction.Workforce.TryReadTraversalPolicy(people[1],out var b),Is.True);
            var visitor = new TraversalPolicy(canSwim:true);
            mode.value = "모두 허용"; Check(true,true,true);
            mode.value = "주민만"; Check(true,true,false);
            for (int i=0;i<8;i++)yield return null;
            capture(EvidencePath("residents.png"));
            mode.value = "지정 주민";
            var choice = ui.Q<Toggle>("door-resident-"+people[0]); Assert.That(choice,Is.Not.Null);
            choice.value = true; Check(true,false,false);
            for (int i=0;i<8;i++)yield return null;
            capture(EvidencePath("selected-residents.png"));
            log.WriteLine("PASS actual Demo UI: everyone/residents/selected; real worker policies and visitor navigation step");
            var saved = GridWorldPersistence.Capture(world);
            string json=JsonUtility.ToJson(saved,true);File.WriteAllText(EvidencePath("selected-door-save.json"),json);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(json),world,out var restored,out var error),Is.True,error);
            Assert.That(restored.Construction.Workforce.TryReadTraversalPolicy(people[0],out var ra),Is.True);
            Assert.That(restored.Construction.Workforce.TryReadTraversalPolicy(people[1],out var rb),Is.True);
            Assert.That(restored.Navigation.IsStepCurrent(step,ra),Is.True);
            Assert.That(restored.Navigation.IsStepCurrent(step,rb),Is.False);
            Assert.That(restored.Grid.GetBoundary(edge).Admission.ResidentIds,Is.EqualTo(new[]{people[0]}));
            log.WriteLine("PASS JSON restoration preserves selected IDs and reconstructs worker identity");
            Assert.That(restored.CharacterOrderCommands.TrySetDrafted(people[0],true,out var orderReason),Is.True,orderReason);
            Assert.That(restored.CharacterOrderCommands.TryIssue(people[0],new DungeonStory.World.CharacterOrders.OrderTarget("tactics","35:9","move"),out orderReason),Is.True,orderReason);
            AdvanceTo(new CellCoord(35,9));
            var restoredDoor=restored.Grid.GetBoundary(edge);
            Assert.That(restored.TryChangeBoundary(edge,restoredDoor.WithDoorOpen(false),out _,out _),Is.True);
            Assert.That(restored.CharacterOrderCommands.TryIssue(people[0],new DungeonStory.World.CharacterOrders.OrderTarget("tactics","36:9","move"),out orderReason),Is.True,orderReason);
            AdvanceTo(new CellCoord(36,9));
            log.WriteLine("PASS actual restored resident opens selected-only door and walks through; no position injection");
            void AdvanceTo(CellCoord destination)
            {
                bool arrived=false;
                for(int tick=0;tick<1200;tick++)
                {
                    restored.Tick(.1,host.EnvironmentInputs);
                    restored.Construction.Workforce.TryReadWorker(people[0],out var worker);
                    if(worker.Cell==destination){arrived=true;break;}
                }
                Assert.That(arrived,Is.True,"actual permitted resident reaches "+destination);
            }
            var damaged=JsonUtility.FromJson<GridWorldSaveData>(json);
            var record=damaged.doorAccess.Single(d=>d.x==edge.X&&d.y==edge.Y);
            record.allowedResidents=new[]{people[0],people[0]};
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(damaged,world,out _,out _),Is.False);
            Assert.That(world.Grid.GetBoundary(edge).Admission.ResidentIds.Count,Is.EqualTo(1));
            mode.value = "출입 금지"; Check(false,false,false);
            for(int i=0;i<8;i++)yield return null;
            capture(EvidencePath("forbidden.png"));
            var prior=world.Grid.GetBoundary(edge);
            Assert.That(world.TryChangeBoundary(edge,prior.WithDoorOpen(! (prior.Kind==BoundaryKind.OpenDoor)),out _,out _),Is.True);
            Check(false,false,false);
            Assert.That(world.TrySetDoorAdmission(new BoundaryCoord(0,0,BoundaryAxis.Horizontal),DoorAdmission.Everyone,out _),Is.False);
            Assert.That(world.TrySetDoorAdmission(edge,new DoorAdmission(DoorAdmissionMode.SelectedResidents,new[]{"missing-resident"}),out _),Is.False);
            mode.value = "모두 허용"; Check(true,true,true);
            log.WriteLine("PASS closed/open deny-all, stale selection rejection, malformed save rejection, restore everyone");
            void Check(bool residentA,bool residentB,bool customer)
            {
                Assert.That(world.Navigation.IsStepCurrent(step,a),Is.EqualTo(residentA));
                Assert.That(world.Navigation.IsStepCurrent(step,b),Is.EqualTo(residentB));
                Assert.That(world.Navigation.IsStepCurrent(step,visitor),Is.EqualTo(customer));
            }
        }
    }
}
