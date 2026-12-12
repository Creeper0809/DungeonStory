using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureDemoResearch(Camera camera, Action<string> capture, string[] people)
        {
            const string bench="demo-research-built", project="research:field-medicine", recipe="field-dressing";
            var world=host.World;
            host.SetSimulationSpeed(0);
            using var log=new StreamWriter(EvidencePath("demo-research.txt")){AutoFlush=true};
            using var trace=new StreamWriter(EvidencePath("research-frames.tsv")){AutoFlush=true};
            trace.WriteLine("frame\treal\tgame\tphase\twork\trequired\tresearcher\tactive\twood");
            string folder=EvidencePath("research-frames");Directory.CreateDirectory(folder);
            var cell=new CellCoord(25,9);
            Assert.That(world.Facilities.IsRecipeUnlocked("research-bench",recipe),Is.False);
            Assert.That(world.Facilities.TryGetSnapshot("demo-supplies",out var supplies),Is.True);
            int beforeWood=supplies.Inventory.Count("wood");
            Assert.That(world.Construction.TryStart(bench,"research-bench",cell,0,out var reason),Is.True,reason);
            Assert.That(world.Residents.TrySetWorkPriority(people[1],ResidentWorkKinds.Research,1),Is.True);
            log.WriteLine("Inputs: actual DemoTitle seed61429, original 6 residents/inventory/needs. Public construction command at25,9; one resident research priority1; normal1x/3x speeds; research queued through actual facility UI. No resource/progress/position injection.");
            camera.orthographicSize=4.5f;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(25,10.5f,-10));
            for(int i=0;i<8;i++)yield return null;
            capture(EvidencePath("research-blueprint.png"));
            var root=host.GetComponent<UIDocument>().rootVisualElement;
            host.SetSimulationSpeed(3);
            double began=Time.realtimeSinceStartupAsDouble,next=began,completedAt=-1;
            int frame=0,activeFrames=0;bool queued=false,completed=false;
            while(Time.realtimeSinceStartupAsDouble-began<100)
            {
                while(Time.realtimeSinceStartupAsDouble<next)yield return null;
                bool built=world.Facilities.TryGetSnapshot(bench,out _);
                if(built && !queued)
                {
                    host.SetSimulationSpeed(0);
                    log.WriteLine("BUILT game="+world.Facilities.SimulatedSeconds);
                    var point=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(cell.X+.5f,cell.Y+.5f,0));
                    Assert.That(host.Selection.TrySelect(point),Is.True);
                    host.GetComponent<GridSandboxTools>().SendMessage("Apply",host.Selection.SelectedCell.Value,SendMessageOptions.RequireReceiver);
                    for(int i=0;i<8;i++)yield return null;
                    log.WriteLine("INITIAL SELECTION "+root.Q<Label>("selection-summary").text);
                    for(int cycle=0;cycle<people.Length+2 && root.Q("research-settings").resolvedStyle.display==DisplayStyle.None;cycle++)
                    {
                        var nextTarget=root.Q<Button>("facility-next");
                        Assert.That(nextTarget.enabledInHierarchy,Is.True);
                        using(var submit=NavigationSubmitEvent.GetPooled()){submit.target=nextTarget;nextTarget.SendEvent(submit);}
                        for(int i=0;i<8;i++)yield return null;
                    }
                    capture(EvidencePath("research-selected.png"));
                    Assert.That(root.Q("research-settings").resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex),"Research facility must be the inspected target");
                    log.WriteLine("RESEARCH SELECTION "+root.Q<Label>("selection-summary").text);
                    var choice=root.Q<DropdownField>("research-project");
                    Assert.That(choice,Is.Not.Null);choice.value=project;
                    for(int i=0;i<3;i++)yield return null;
                    var button=root.Q<Button>("facility-research-add");
                    Assert.That(button.enabledInHierarchy,Is.True);
                    using(var submit=NavigationSubmitEvent.GetPooled()){submit.target=button;button.SendEvent(submit);}
                    log.WriteLine("QUEUE UI status="+root.Q<Label>("status").text+" choice="+choice.value);
                    Assert.That(world.Research.TryRead(project,out var scheduled)&&scheduled.IsQueued,Is.True,"Actual UI queues selected research");
                    queued=true;capture(EvidencePath("research-queued.png"));
                    host.SetSimulationSpeed(1);
                }
                Assert.That(world.Research.TryRead(project,out var state),Is.True);
                if(state.IsActive){activeFrames++;if(activeFrames==15)capture(EvidencePath("research-working.png"));}
                if(state.IsCompleted && !completed)
                {
                    completed=true;completedAt=Time.realtimeSinceStartupAsDouble;
                    Assert.That(world.Facilities.IsRecipeUnlocked("research-bench",recipe),Is.True,"Medicine really unlocks the dressing recipe");
                    capture(EvidencePath("research-complete.png"));
                    log.WriteLine("COMPLETED game="+world.Facilities.SimulatedSeconds+" recipe unlocked="+recipe);
                }
                world.Facilities.TryGetSnapshot("demo-supplies",out supplies);
                string phase=!built?"construction":completed?"completed":state.IsActive?"research":"arrival";
                trace.WriteLine($"{frame}\t{Time.realtimeSinceStartupAsDouble-began:R}\t{world.Facilities.SimulatedSeconds:R}\t{phase}\t{state.Work:R}\t{state.RequiredWork:R}\t{state.ResearcherId}\t{state.IsActive}\t{supplies.Inventory.Count("wood")}");
                capture(Path.Combine(folder,$"{frame:D5}.bmp"));
                if(frame%100==0)
                {
                    log.WriteLine($"PROGRESS frame={frame} phase={phase} work={state.Work:F3}/{state.RequiredWork} worker={state.ResearcherId}");
                    foreach(var w in world.Construction.Workforce.WorkerSnapshots)log.WriteLine($"WORKER {w.Id} {w.Cell} {w.Stage}");
                }
                frame++;next=Time.realtimeSinceStartupAsDouble+.05;
                if(completed && Time.realtimeSinceStartupAsDouble-completedAt>=2)break;
                yield return null;
            }
            host.SetSimulationSpeed(0);
            Assert.That(completed,Is.True,"Actual Demo construction, researcher arrival and work must complete");
            Assert.That(activeFrames,Is.GreaterThan(0));
            world.Facilities.TryGetSnapshot("demo-supplies",out supplies);
            Assert.That(supplies.Inventory.Count("wood"),Is.EqualTo(beforeWood-2),"Two real starting wood consumed by bench construction");
            string json=JsonUtility.ToJson(GridWorldPersistence.Capture(world),true);
            File.WriteAllText(EvidencePath("research-complete-save.json"),json);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(json),world,out var restored,out reason),Is.True,reason);
            Assert.That(restored.Research.TryRead(project,out var completedState)&&completedState.IsCompleted,Is.True);
            Assert.That(restored.Facilities.IsRecipeUnlocked("research-bench",recipe),Is.True);
            Assert.That(restored.Facilities.TryGetSnapshot(bench,out _),Is.True);
            log.WriteLine("PASS actual Demo construction/material consumption, UI research queue, real resident work, recipe unlock, JSON restoration. Frames="+frame+" activeFrames="+activeFrames);
        }
    }
}
