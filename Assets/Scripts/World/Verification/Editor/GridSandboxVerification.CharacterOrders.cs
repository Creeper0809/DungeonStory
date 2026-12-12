using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Environment;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using MouseButton = UnityEngine.InputSystem.LowLevel.MouseButton;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool CharacterOrdersOnly=>System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CHARACTER_ORDERS")=="1";
        private static IEnumerable CaptureCharacterOrders()
        {
            var checks=new List<string>();int count=RunWeaponPublicTests(typeof(CharacterOrdersTests),checks);
            Assert.That(count,Is.EqualTo(10),"Every declared contract must actually run.");
            File.WriteAllLines(EvidencePath("directed-contracts.txt"),checks);
            Assert.That(checks.Any(s=>s.StartsWith("FAIL ")),Is.False,string.Join("\n",checks));
            var world=EquipmentWorldTests.Create();
            string item=EquipmentWorldTests.CreateShirt(world);var pileCell=new CellCoord(5,0);
            Assert.That(world.Construction.Ground.TryDrop(pileCell,"wood",8),Is.True);
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            var camera=host.WorldCamera;camera.orthographicSize=3.6f;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(7.5f,.5f,0))-camera.transform.forward*20;
            var document=host.GetComponent<UIDocument>();var root=document.rootVisualElement;
            capturedPanel=document.panelSettings;previousUiTarget=capturedPanel.targetTexture;
            uiTarget=new RenderTexture(2560,1440,24,RenderTextureFormat.ARGB32);uiTarget.Create();capturedPanel.targetTexture=uiTarget;
            var previousTarget=camera.targetTexture;camera.targetTexture=uiTarget;
            string folder=EvidencePath("directed-frames");Directory.CreateDirectory(folder);int frame=0;
            var oldBackground=InputSystem.settings.backgroundBehavior;
            var oldEditorInput=InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode=InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var mouse=InputSystem.AddDevice<Mouse>("DirectedOrdersQA");
            try
            {
                for(int i=0;i<8;i++)yield return null;
                foreach(var step in ClickActor(EquipmentWorldTests.Actor))yield return step;
                CaptureProjectileFrame(camera,EvidencePath("selection-attempt.png"));
                File.WriteAllText(EvidencePath("input-observation.txt"),$"screen={Screen.width}x{Screen.height} camera={camera.pixelRect} selectedCell={host.Selection.SelectedCell} mouse={mouse.position.ReadValue()} focused={Application.isFocused}\n");
                Assert.That(root.Q("directed-selection").resolvedStyle.display,Is.Not.EqualTo(DisplayStyle.None),"Left-click must select a real resident.");
                foreach(var step in ClickCell(pileCell,MouseButton.Right))yield return step;
                Assert.That(root.Q("directed-menu").resolvedStyle.display,Is.Not.EqualTo(DisplayStyle.None),"Right-click must open an actual context menu.");
                CaptureProjectileFrame(camera,Path.Combine(folder,(frame++).ToString("D3")+"-haul-menu.png"));
                var button=root.Query<Button>().ToList().First(b=>b.name.StartsWith("directed-order-") && b.text.Contains("운반"));
                using(var submit=NavigationSubmitEvent.GetPooled()) {submit.target=button;button.SendEvent(submit);}
                Assert.That(world.CharacterOrderQuery.TryRead(EquipmentWorldTests.Actor,out _),Is.True);
                for(int i=0;i<600 && world.CharacterOrderQuery.TryRead(EquipmentWorldTests.Actor,out var order);i++)
                {
                    Assert.That(order.State,Is.Not.EqualTo(DirectedOrderState.Failed),order.Reason);
                    world.Tick(.1,new EnvironmentStepInputs(20,70));yield return null;
                    if(i%5==0)CaptureProjectileFrame(camera,Path.Combine(folder,(frame++).ToString("D3")+"-hauling.png"));
                }
                Assert.That(world.Facilities.TryGetSnapshot(EquipmentWorldTests.Storage,out var stock) && stock.Inventory.Count("wood")==8,Is.True);
                foreach(var step in ClickCell(stock.Cell,MouseButton.Right))yield return step;
                CaptureProjectileFrame(camera,Path.Combine(folder,(frame++).ToString("D3")+"-equipment-menu.png"));
                button=root.Query<Button>().ToList().First(b=>b.name.StartsWith("directed-order-") && b.text.Contains("착용"));
                using(var submit=NavigationSubmitEvent.GetPooled()) {submit.target=button;button.SendEvent(submit);}
                for(int i=0;i<600 && !world.EquipmentQuery.ReadLoadout(EquipmentWorldTests.Actor).Any(w=>w.Instance==item);i++)
                {
                    world.Tick(.1,new EnvironmentStepInputs(20,70));yield return null;
                    if(i%5==0)CaptureProjectileFrame(camera,Path.Combine(folder,(frame++).ToString("D3")+"-wearing.png"));
                }
                Assert.That(world.EquipmentQuery.ReadLoadout(EquipmentWorldTests.Actor).Any(w=>w.Instance==item),Is.True);
                CaptureProjectileFrame(camera,Path.Combine(folder,(frame++).ToString("D3")+"-completed.png"));
                world=ProductionOrderTests.CreateStaffedScene();world.Tick(.1,new EnvironmentStepInputs(20,70));
                Assert.That(world.Residents.TrySetWorkPriority("resident",DungeonStory.World.Residents.ResidentWorkKinds.Production,1),Is.True);
                Assert.That(world.Facilities.TryQueueProduction("kiln",1),Is.True);
                host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
                for(int i=0;i<6;i++)yield return null;
                foreach(var step in ClickActor("resident"))yield return step;
                foreach(var step in ClickCell(new CellCoord(8,0),MouseButton.Right))yield return step;
                CaptureProjectileFrame(camera,Path.Combine(folder,(frame++).ToString("D3")+"-production-menu.png"));
                button=root.Query<Button>().ToList().First(b=>b.name.StartsWith("directed-order-") && b.text.Contains("제작"));
                Assert.That(button.enabledInHierarchy,Is.True);
                using(var submit=NavigationSubmitEvent.GetPooled()){submit.target=button;button.SendEvent(submit);}
                for(int i=0;i<600 && world.CharacterOrderQuery.TryRead("resident",out _);i++)
                {
                    world.Tick(.1,new EnvironmentStepInputs(20,70));yield return null;
                    if(i%10==0)CaptureProjectileFrame(camera,Path.Combine(folder,(frame++).ToString("D3")+"-producing.png"));
                }
                Assert.That(world.CharacterOrderQuery.TryRead("resident",out _),Is.False);
                Assert.That(world.Residents.GetRecentActivity("resident").Any(e=>e.Description.Contains("지시 완료")),Is.True);
                world=BuffetPlanTests.CreateScene();Assert.That(world.Shops.TrySetBuffetPlan(BuffetPlanTests.Counter,BuffetPlanTests.Menu,4,10),Is.True);
                host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
                for(int i=0;i<6;i++)yield return null;
                foreach(var step in ClickActor("resident"))yield return step;
                foreach(var step in ClickCell(world.Facilities.Snapshots.Single(s=>s.Id==BuffetPlanTests.Counter).Cell,MouseButton.Right))yield return step;
                CaptureProjectileFrame(camera,Path.Combine(folder,(frame++).ToString("D3")+"-cooking-menu.png"));
                button=root.Query<Button>().ToList().First(b=>b.name.StartsWith("directed-order-") && b.text.Contains("조리"));
                Assert.That(button.enabledInHierarchy,Is.True);
                using(var submit=NavigationSubmitEvent.GetPooled()){submit.target=button;button.SendEvent(submit);}
                for(int i=0;i<600 && world.CharacterOrderQuery.TryRead("resident",out _);i++)
                {
                    world.Tick(.1,new EnvironmentStepInputs(20,70));yield return null;
                    if(i%10==0)CaptureProjectileFrame(camera,Path.Combine(folder,(frame++).ToString("D3")+"-cooking.png"));
                }
                Assert.That(world.CharacterOrderQuery.TryRead("resident",out _),Is.False);
                Assert.That(world.Facilities.Snapshots.Single(s=>s.Id==BuffetPlanTests.Counter).Inventory.Count("stew"),Is.GreaterThan(4));
                CaptureProjectileFrame(camera,Path.Combine(folder,(frame++).ToString("D3")+"-dish-completed.png"));
                checks.Add("PASS actual Input System resident left-click -> target right-click -> UITK work menu -> real hauling and equipment collection/wear.");
                checks.Add("PASS actual production and cooking context buttons complete a real batch/dish; directive journal and stock/equipment conservation.");
                File.WriteAllLines(EvidencePath("directed-ui.txt"),checks.TakeLast(2));
            }
            finally {InputSystem.RemoveDevice(mouse);InputSystem.settings.backgroundBehavior=oldBackground;InputSystem.settings.editorInputBehaviorInPlayMode=oldEditorInput;camera.targetTexture=previousTarget;}
            IEnumerable ClickActor(string actor)
            {
                var people=world.Construction.Workforce.WorkerSnapshots;
                int index=0;while(people[index].Id!=actor)index++;
                var point=host.GetComponent<DungeonStory.World.Presentation.GridFacilityView>().GetDisplayedWorkerPosition(people[index],index);
                foreach(var step in ClickAt(point,MouseButton.Left))yield return step;
            }
            IEnumerable ClickCell(CellCoord cell,MouseButton button)
            {foreach(var step in ClickAt(new Vector2(cell.X+.5f,cell.Y+.5f),button))yield return step;}
            IEnumerable ClickAt(Vector2 gridPoint,MouseButton button)
            {
                var point=camera.WorldToScreenPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(gridPoint.x,gridPoint.y,0)));
                InputSystem.QueueStateEvent(mouse,new MouseState{position=new Vector2(point.x,point.y)}.WithButton(button));
                for(int i=0;i<4;i++)yield return null;
                InputSystem.QueueStateEvent(mouse,new MouseState{position=new Vector2(point.x,point.y)});
                for(int i=0;i<4;i++)yield return null;
            }
        }
    }
}
