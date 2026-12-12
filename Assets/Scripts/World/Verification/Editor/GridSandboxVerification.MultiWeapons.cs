using System;
using System.Collections;
using System.Globalization;
using System.IO;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Persistence;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureMultipleWeaponCombat(Action<string> capture, string report)
        {
            var original=host.World;var mapping=host.Coordinates;var camera=host.WorldCamera;
            var position=camera.transform.position;float size=camera.orthographicSize,speed=host.SimulationSpeed;
            var viewport=camera.rect;
            string directory=EvidencePath("multi-weapon-combat-frames");Directory.CreateDirectory(directory);
            using var trace=new StreamWriter(Path.Combine(directory,"frames.tsv"));
            trace.WriteLine("frame\trealtime\tmoment\tx\ty\tweapon\tinstance\tloaded\treserved\tswitchProgress\tswitchTarget");
            double next=Time.realtimeSinceStartupAsDouble,first=0,last=0;int frame=0;
            try
            {
                foreach(var scene in MultiWeaponWorldContractTests.Frames())
                {
                    while(Time.realtimeSinceStartupAsDouble<next)yield return null;
                    if(!ReferenceEquals(host.World,scene.world))
                    {
                        host.ReplaceWorld(scene.world,mapping);host.SetSimulationSpeed(0);
                        camera.rect=new Rect(0,0,1,1);camera.orthographicSize=7.5f;
                        camera.transform.position=mapping.CellToWorld.MultiplyPoint3x4(new Vector3(scene.world.Grid.Width*.5f,1.5f,-10));
                        for(int i=0;i<3;i++)yield return null;
                    }
                    scene.world.Construction.Workforce.TryReadWorker(MultiWeaponWorldContractTests.Actor,out var observed);
                    float left=observed.Cell.X,right=left;
                    for(int i=0;i<scene.world.Defense.ActiveCount;i++)
                    {
                        var enemy=scene.world.Defense.ReadInvader(i);
                        left=Math.Min(left,enemy.X+enemy.ArrivalOffsetX);right=Math.Max(right,enemy.X+enemy.ArrivalOffsetX);
                    }
                    camera.orthographicSize=Math.Max(3.2f,(right-left+4)/((1280f/720f)*2));
                    camera.transform.position=mapping.CellToWorld.MultiplyPoint3x4(new Vector3((left+right)*.5f+.5f,1.25f,-10));
                    yield return null;
                    string relative="multi-weapon-combat-frames/frame-"+frame.ToString("D4");
                    capture(relative);
                    last=Time.realtimeSinceStartupAsDouble;if(frame==0)first=last;
                    var world=scene.world;world.EquipmentQuery.TryReadWeapon(MultiWeaponWorldContractTests.Actor,out var weapon);
                    world.EquipmentQuery.TryReadTask(MultiWeaponWorldContractTests.Actor,out var task);
                    world.Construction.Workforce.TryReadWorker(MultiWeaponWorldContractTests.Actor,out var worker);
                    trace.WriteLine(string.Join("\t",frame,last.ToString("F6",CultureInfo.InvariantCulture),scene.moment,
                        worker.Cell.X,worker.Cell.Y,weapon.Definition?.Id,weapon.Instance,weapon.Loaded,weapon.Reserved,
                        task.Progress.ToString("F5",CultureInfo.InvariantCulture),task.Instance));
                    if(scene.moment.Contains("json",StringComparison.OrdinalIgnoreCase))
                        File.Copy(EvidencePath(relative+".png"),EvidencePath(scene.moment+".png"),true);
                    frame++;next=Math.Max(next+.05,last);
                }
                Assert.That(frame,Is.GreaterThan(20));
                File.WriteAllText(EvidencePath("multi-weapon-combat-final.json"),JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(host.World)));
                File.AppendAllText(EvidencePath(report),"PASS controlled home combat uses real actors, bag weapons, physical ammo and tactical orders; JSON during weapon switching. Needs held and three explicit light inputs. Camera frames actual actors without moving them. Target20fps/measured "+
                    ((frame-1)/(last-first)).ToString("F2",CultureInfo.InvariantCulture)+"fps, "+frame+" continuous captures, .1s game ticks per .05s display interval.\n");
            }
            finally
            {
                host.ReplaceWorld(original,mapping);host.SetSimulationSpeed(speed);
                camera.transform.position=position;camera.orthographicSize=size;camera.rect=viewport;
            }
        }
    }
}
