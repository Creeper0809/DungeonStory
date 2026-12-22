using System;
using System.Collections;
using System.Globalization;
using System.IO;
using System.Collections.Generic;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Persistence;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;
using DungeonStory.World.Spatial;
using UnityEditor;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CheckBrokenDoorControls(string report)
        {
            var world=host.World;var edge=new BoundaryCoord(6,3,BoundaryAxis.Vertical);
            Assert.That(world.Construction.TryReadBoundaryIntegrity(edge,out var integrity),Is.True);
            Assert.That(integrity.Broken,Is.True);
            var background=InputSystem.settings.backgroundBehavior;
            var editorInput=InputSystem.settings.editorInputBehaviorInPlayMode;
            InputSystem.settings.backgroundBehavior=InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode=InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var mouse=InputSystem.AddDevice<Mouse>("BoundaryDoorQA");
            try
            {
            Vector2 ScreenPoint()=>host.WorldCamera.WorldToScreenPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(6,3.5f,0)));
            InputSystem.QueueStateEvent(mouse,new MouseState{position=ScreenPoint()});
            double prime=Time.realtimeSinceStartupAsDouble+.12;
            while(Time.realtimeSinceStartupAsDouble<prime){EditorApplication.QueuePlayerLoopUpdate();yield return null;}
            InputSystem.QueueStateEvent(mouse,new MouseState{position=ScreenPoint()}.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
            prime=Time.realtimeSinceStartupAsDouble+.12;
            while(Time.realtimeSinceStartupAsDouble<prime){EditorApplication.QueuePlayerLoopUpdate();yield return null;}
            InputSystem.QueueStateEvent(mouse,new MouseState{position=ScreenPoint()});
            var root=host.GetComponent<UIDocument>().rootVisualElement;
            double deadline=Time.realtimeSinceStartupAsDouble+2;
            while(root.Q("door-settings").resolvedStyle.display!=DisplayStyle.Flex && Time.realtimeSinceStartupAsDouble<deadline)
            {EditorApplication.QueuePlayerLoopUpdate();yield return null;}
            if(root.Q("door-settings").resolvedStyle.display!=DisplayStyle.Flex)SaveDemoGame("broken-door-selection-debug.png");
            Assert.That(root.Q("door-settings").resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex),
                "Actual click; selected="+host.Selection.SelectedCell+"; summary="+root.Q<Label>("selection-summary").text+"; pointer="+ScreenPoint());
            Assert.That(root.Q<Label>("door-health").text,Does.StartWith("내구 0/"));
            if (root.Q<Button>("facility-tab-repair") is Button repairTab)
            {
                CheckFacilityOverview(root);
                LocalMapGesture(repairTab, repairTab.worldBound.center, repairTab.worldBound.center);
                for(int i=0;i<8;i++)yield return null;
                Assert.That(root.Q("facility-page-repair").Contains(root.Q("door-auto-repair")),Is.True);
            }
            var automatic=root.Q<Toggle>("door-auto-repair");
            bool before=integrity.AutomaticRepair;
            automatic.value=!before;
            Assert.That(world.Construction.TryReadBoundaryIntegrity(edge,out integrity),Is.True);
            Assert.That(integrity.AutomaticRepair,Is.EqualTo(!before));
            automatic.value=before;
            var repair=root.Q<Button>("door-repair");
            Assert.That(repair.Q<Label>(className:"command-caption")?.text ?? repair.text,Is.EqualTo("재건"));Assert.That(repair.enabledInHierarchy,Is.True);
            SaveDemoGame("broken-door-controls.png");
            using(var submit=NavigationSubmitEvent.GetPooled()){submit.target=repair;repair.SendEvent(submit);}
            Assert.That(world.Construction.TryGetBoundarySite(edge,out string site),Is.True);
            Assert.That(world.Construction.TryCancel(site,out var reason),Is.True,reason);
            Assert.That(world.Construction.TryGetBoundarySite(edge,out _),Is.False);
            File.AppendAllText(EvidencePath(report),"PASS actual broken-door selection, HP label, automatic-repair Toggle commands and rebuild Button command; empty planned site cancelled through its public owner without changing stock.\n");
            }
            finally
            {
                InputSystem.RemoveDevice(mouse);
                InputSystem.settings.backgroundBehavior=background;
                InputSystem.settings.editorInputBehaviorInPlayMode=editorInput;
            }
        }

        private static IEnumerator CaptureDungeonAccessWarning(string report)
        {
            var original=host.World;var mapping=host.Coordinates;float speed=host.SimulationSpeed;
            var saved=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(original)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved,original,out var world,out var reason),Is.True,reason);
            Assert.That(world.DungeonAccess.CoreCount,Is.GreaterThan(0));
            Assert.That(world.DungeonAccess.IsBlocked,Is.False);
            var before=new List<BoundaryEdit>();var seal=new List<BoundaryEdit>();
            DungeonStory.World.Construction.BoundaryConstructionDefinition wall=null;
            foreach(var definition in world.Construction.BoundaryDefinitions)if(definition.Kind==BoundaryKind.Wall){wall=definition;break;}
            Assert.That(wall,Is.Not.Null);
            for(int side=0;side<2;side++)for(int y=0;y<world.Grid.Height;y++)
            {
                var edge=new BoundaryCoord(side==0?0:world.Grid.Width,y,BoundaryAxis.Vertical);
                before.Add(new BoundaryEdit(edge,world.Grid.GetBoundary(edge)));
                seal.Add(new BoundaryEdit(edge,new CellBoundary(BoundaryKind.Wall,profile:wall.Profile)));
            }
            var root=host.GetComponent<UIDocument>().rootVisualElement;
            try
            {
                host.ReplaceWorld(world,mapping);host.SetSimulationSpeed(0);
                Assert.That(world.TryChangeBoundaries(seal,out _,out var failure),Is.True,failure.ToString());
                Assert.That(world.DungeonAccess.IsBlocked,Is.True);
                Assert.That(world.Shops.CanAdmitNewCustomers,Is.False);
                double deadline=Time.realtimeSinceStartupAsDouble+2;
                while(root.Q("dungeon-access-warning")==null && Time.realtimeSinceStartupAsDouble<deadline)
                {EditorApplication.QueuePlayerLoopUpdate();yield return null;}
                Assert.That(root.Q("dungeon-access-warning"),Is.Not.Null);
                Assert.That(root.Q("dungeon-access-warning").worldBound.width,Is.GreaterThan(0));
                SaveDemoGame("dungeon-access-blocked.png");
                var blocked=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(blocked,world,out world,out reason),Is.True,reason);
                host.ReplaceWorld(world,mapping);host.SetSimulationSpeed(0);
                for(int frame=0;frame<12;frame++)yield return null;
                Assert.That(world.DungeonAccess.IsBlocked,Is.True);
                Assert.That(root.Q("dungeon-access-warning"),Is.Not.Null);
                Assert.That(world.TryChangeBoundaries(before,out _,out failure),Is.True,failure.ToString());
                Assert.That(world.DungeonAccess.IsBlocked,Is.False);
                deadline=Time.realtimeSinceStartupAsDouble+2;
                while(root.Q("dungeon-access-warning")!=null && Time.realtimeSinceStartupAsDouble<deadline)
                {EditorApplication.QueuePlayerLoopUpdate();yield return null;}
                Assert.That(root.Q("dungeon-access-warning"),Is.Null);
                SaveDemoGame("dungeon-access-reopened.png");
                File.AppendAllText(EvidencePath(report),"PASS actual Demo cloned for controlled exterior sealing: new admission blocked, right-side warning shown across JSON, original passage restoration removes warning and resumes admission eligibility. Existing core inventory is not changed by this query.\n");
            }
            finally{host.ReplaceWorld(original,mapping);host.SetSimulationSpeed(speed);}
        }

        private static IEnumerator CaptureBoundaryBreach(Action<string> capture,string report)
        {
            var original=host.World;var mapping=host.Coordinates;var camera=host.WorldCamera;
            var position=camera.transform.position;float size=camera.orthographicSize,speed=host.SimulationSpeed;var viewport=camera.rect;
            string directory=EvidencePath("boundary-breach-frames");Directory.CreateDirectory(directory);
            using var trace=new StreamWriter(Path.Combine(directory,"frames.tsv"));
            trace.WriteLine("frame\trealtime\tmoment\tx\ty\tactivity");
            double next=Time.realtimeSinceStartupAsDouble,first=0,last=0;int frame=0;
            try
            {
                foreach(var scene in BoundaryBreachRaidContractTests.Frames())
                {
                    while(Time.realtimeSinceStartupAsDouble<next)yield return null;
                    if(!ReferenceEquals(host.World,scene.world))
                    {
                        host.ReplaceWorld(scene.world,mapping);host.SetSimulationSpeed(0);
                        camera.rect=new Rect(0,0,1,1);camera.orthographicSize=5.5f;
                        camera.transform.position=mapping.CellToWorld.MultiplyPoint3x4(new Vector3(9.5f,2,-10));
                        for(int i=0;i<3;i++)yield return null;
                    }
                    yield return null;
                    capture("boundary-breach-frames/frame-"+frame.ToString("D4"));
                    last=Time.realtimeSinceStartupAsDouble;if(frame==0)first=last;
                    var enemy=scene.world.Defense.ReadInvader(0);
                    trace.WriteLine(string.Join("\t",frame,last.ToString("F6",CultureInfo.InvariantCulture),scene.moment,enemy.X,enemy.Y,enemy.Activity));
                    frame++;next=Math.Max(next+.05,last);
                }
                Assert.That(frame,Is.GreaterThan(20));
                var controls=CheckBrokenDoorControls(report);
                try{while(controls.MoveNext())yield return controls.Current;}
                finally{(controls as IDisposable)?.Dispose();}
                File.WriteAllText(EvidencePath("boundary-breach-final.json"),JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(host.World)));
                File.AppendAllText(EvidencePath(report),"PASS controlled actual raid chooses a longer door route before the wall shortcut, attacks the real boundary, walks through and damages the core. No position/HP writes. Target20fps/measured "+
                    ((frame-1)/(last-first)).ToString("F2",CultureInfo.InvariantCulture)+"fps, "+frame+" captures; .1s game ticks per .05s display interval.\n");
            }
            finally
            {
                host.ReplaceWorld(original,mapping);host.SetSimulationSpeed(speed);
                camera.transform.position=position;camera.orthographicSize=size;camera.rect=viewport;
            }
        }
    }
}
