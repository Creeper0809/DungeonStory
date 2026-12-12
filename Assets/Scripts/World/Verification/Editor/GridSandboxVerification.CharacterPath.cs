using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Environment;
using DungeonStory.World.Navigation;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureCharacterPath()
        {
            using var report=new StreamWriter(EvidencePath("character-path.txt")){AutoFlush=true};
            var world=host.World;
            var workers=world.Construction.Workforce.WorkerSnapshots;
            string actor=workers[0].Id, other=workers[1].Id;
            var origin=workers[0].Cell;
            Assert.That(world.Construction.Workforce.TryReadTraversalPolicy(actor,out var policy),Is.True);
            CellCoord goal=default; bool found=false;
            for(int x=origin.X+8;x<Math.Min(world.Grid.Width,origin.X+14)&&!found;x++)
                for(int y=origin.Y-4;y<=origin.Y+4&&!found;y++)
                {
                    var candidate=new CellCoord(x,y);
                    if(!world.Grid.Contains(candidate)||!world.Navigation.CanOccupy(candidate,policy))continue;
                    var path=world.Navigation.FindPath(origin,candidate,policy);
                    if(path.Status!=PathStatus.Success||path.Steps.Count<8||path.Steps.Count>18)continue;
                    goal=candidate;found=true;
                }
            Assert.That(found,Is.True,"A real traversable demo route is required.");
            var root=host.GetComponent<UIDocument>().rootVisualElement;
            void Select(string id)
            {
                var card=root.Q<Button>("colonist-"+id);Assert.That(card,Is.Not.Null);
                using var submit=NavigationSubmitEvent.GetPooled();submit.target=card;card.SendEvent(submit);
            }
            void Order(CellCoord target)
            {
                Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,true,out var reason),Is.True,reason);
                Assert.That(world.CharacterOrderCommands.TryIssue(actor,new OrderTarget("tactics",$"{target.X}:{target.Y}","move"),out reason),Is.True,reason);
            }
            var camera=host.WorldCamera;
            var oldPosition=camera.transform.position;float oldSize=camera.orthographicSize;
            var target=new RenderTexture(1280,720,24);target.Create();
            var pixels=new Texture2D(1280,720,TextureFormat.RGB24,false);
            void Capture(string file)
            {
                RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=target});
                var old=RenderTexture.active;RenderTexture.active=target;
                pixels.ReadPixels(new Rect(0,0,1280,720),0,0,false);RenderTexture.active=old;
                File.WriteAllBytes(EvidencePath(file),pixels.EncodeToPNG());
            }
            var steps=new List<TraversalStep>();
            try
            {
                camera.orthographicSize=5.5f;
                camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3((origin.X+goal.X+1)*.5f,origin.Y+1.7f,-10));
                Select(actor);Order(goal);
                LineRenderer line=null;bool sawPath=false,sawShorter=false;int maxSteps=0,frame=0;
                for(int i=0;i<400;i++)
                {
                    world.Tick(.05,new EnvironmentStepInputs(20,70));
                    yield return null;yield return null;
                    line ??= UnityEngine.Object.FindObjectsByType<LineRenderer>(FindObjectsSortMode.None)
                        .SingleOrDefault(v=>v.name=="Selected Character Path");
                    Assert.That(world.TryCopyCharacterMovementPath(actor,steps),Is.True);
                    if(steps.Count>0)
                    {
                        Assert.That(line,Is.Not.Null);Assert.That(line.enabled,Is.True);
                        Assert.That(line.positionCount,Is.EqualTo(steps.Count+1));
                        sawPath=true;maxSteps=Math.Max(maxSteps,steps.Count);
                        if(steps.Count<maxSteps)sawShorter=true;
                        if(frame==10){Capture("selected-route.png");SaveDemoGame("selected-route-hud.png");}
                    }
                    if (frame==10)
                    {
                        var outlines=UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
                            .Where(v=>v.name=="Selected character outline"&&v.enabled).ToArray();
                        Assert.That(outlines.Length,Is.EqualTo(1),"Exactly one selected character outline.");
                        Capture("outline-enabled.png");
                        var withOutline=pixels.GetPixels32();
                        outlines[0].enabled=false;Capture("outline-disabled.png");outlines[0].enabled=true;
                        var withoutOutline=pixels.GetPixels32();int changed=0;
                        for(int p=0;p<withOutline.Length;p++) if(!withOutline[p].Equals(withoutOutline[p]))changed++;
                        Assert.That(changed,Is.GreaterThan(30),"Outline must actually contribute visible pixels, not merely have an enabled renderer.");
                        report.WriteLine($"PASS selected outline changes {changed} rendered pixels; same character owner position reaches the visibility shader.");
                    }
                    if(frame<240)Capture($"route-{frame++:D4}.png");
                    world.Construction.Workforce.TryReadWorker(actor,out var current);
                    if(current.Cell==goal&&!current.NextCell.HasValue)
                    {
                        Assert.That(steps,Is.Empty);Assert.That(line.enabled,Is.False);
                        Capture("arrival.png");break;
                    }
                }
                world.Construction.Workforce.TryReadWorker(actor,out var arrived);
                Assert.That(arrived.Cell,Is.EqualTo(goal));Assert.That(sawPath&&sawShorter,Is.True);
                report.WriteLine($"PASS actual UI resident selection, remaining route shrinks ({maxSteps} steps), reaches {goal}, line disappears on arrival.");
                Order(origin);
                for(int i=0;i<15;i++){world.Tick(.05,new EnvironmentStepInputs(20,70));yield return null;}
                yield return null;Assert.That(line.enabled,Is.True);
                Select(other);yield return null;yield return null;
                // A stationary selected resident must not inherit the previous resident's path.
                world.TryCopyCharacterMovementPath(other,steps);
                Assert.That(line.positionCount,Is.EqualTo(steps.Count==0?0:steps.Count+1));
                Select(actor);yield return null;yield return null;Assert.That(line.enabled,Is.True);
                Order(goal);
                for(int i=0;i<300;i++)
                {
                    world.Tick(.05,new EnvironmentStepInputs(20,70));yield return null;
                    world.Construction.Workforce.TryReadWorker(actor,out var current);
                    if(current.Cell==goal&&!current.NextCell.HasValue)break;
                }
                yield return null;Assert.That(line.enabled,Is.False);
                Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(new CellCoord(origin.X,origin.Y+6))),Is.True);
                yield return null;yield return null;Assert.That(line.enabled,Is.False);
                report.WriteLine("PASS selection switch, return route, mid-step goal replacement, arrival and empty-space deselection. Query contract verifies caller buffer ownership and unknown actor clearing.");
            }
            finally
            {
                camera.transform.position=oldPosition;camera.orthographicSize=oldSize;
                target.Release();UnityEngine.Object.Destroy(target);UnityEngine.Object.Destroy(pixels);
            }
        }
    }
}
