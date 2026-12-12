using System;
using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEditor;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static void AuthorStateDetailContent()
        {
            var table=AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Settings/World/Demo/DemoCommons.asset");
            var furnishing=AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Settings/World/SandboxContent/Quests/Dining table furnishing.asset");
            using(var edit=new SerializedObject(table))
            {
                var features=edit.FindProperty("features");bool present=false;
                for(int i=0;i<features.arraySize;i++)present|=features.GetArrayElementAtIndex(i).objectReferenceValue==furnishing;
                if(!present) { int index=features.arraySize;features.arraySize++;features.GetArrayElementAtIndex(index).objectReferenceValue=furnishing;edit.ApplyModifiedPropertiesWithoutUndo(); }
            }
            var art=AssetDatabase.LoadAssetAtPath<ScriptableObject>("Assets/Resources/FacilityArtCatalog.asset");
            using(var edit=new SerializedObject(art))
            {
                var entries=edit.FindProperty("entries");
                for(int i=0;i<entries.arraySize;i++)
                {
                    var entry=entries.GetArrayElementAtIndex(i);
                    if(entry.FindPropertyRelative("definition").objectReferenceValue!=table)continue;
                    entry.FindPropertyRelative("detailOrigin").vector2Value=new Vector2(0,.94f);
                    entry.FindPropertyRelative("detailWidth").floatValue=.85f;
                }
                edit.ApplyModifiedPropertiesWithoutUndo();
            }
            AssetDatabase.SaveAssets();
        }
        private static IEnumerator CaptureStateDetails(GridWorld world, Camera camera, Action<string> capture, string metal, string cloth)
        {
            DungeonStory.Tests.WorldContracts.WoundMendingContractTests.Verify();
            using var report = new StreamWriter(EvidencePath("state-details.txt"));
            report.WriteLine("PASS actual wound dressing/material/restore public contracts."); report.Flush();
            Assert.That(world.Facilities.TryPlaceForSetup("detail-storage", "demo-start-storage", new CellCoord(10,9),0,out string reason),Is.True,reason);
            host.ReplaceWorld(world,host.Coordinates);
            camera.orthographicSize=4.8f;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(10,10.6f,-10));
            host.SetSimulationSpeed(1);
            double until=Time.realtimeSinceStartupAsDouble+.6;
            while(Time.realtimeSinceStartupAsDouble<until) yield return null;
            host.SetSimulationSpeed(0);
            capture(EvidencePath("details-empty.png"));
            Assert.That(world.Facilities.TryDepositItem("detail-storage","wood",6),Is.True);
            Assert.That(world.Facilities.TryDepositItem("detail-storage","stone",4),Is.True);
            foreach(var pair in new[]{("cloth","quest:red-cloth"),("vase","quest:table-vase")})
            {
                Assert.That(world.Facilities.TryRequestAttachment("surface-light-table",pair.Item1,pair.Item2,out reason),Is.True,reason);
                Assert.That(world.Facilities.TryDepositItem("surface-light-table",pair.Item2,1),Is.True);
            }
            host.SetSimulationSpeed(1);
            until=Time.realtimeSinceStartupAsDouble+1;
            while(Time.realtimeSinceStartupAsDouble<until)yield return null;
            host.SetSimulationSpeed(0);
            Assert.That(world.Facilities.ReadAttachments("surface-light-table").Count(a=>a.AppliedItem!=null),Is.EqualTo(2));
            for(int i=0;i<4;i++)yield return null;
            capture(EvidencePath("details-stock-furnishings.png"));
            report.WriteLine("PASS real stock deposits and two installed table attachments; empty/stock PNGs use same camera.");report.Flush();
            Assert.That(world.Bodies.TryInjure(cloth,"hand:left",3),Is.True);
            var checkpoint=GridWorldPersistence.Capture(world);
            checkpoint.construction.workers.Single(w=>w.id==cloth).body.dressings=new[]{"hand:left"};
            checkpoint.calendar.elapsedSeconds=100;
            checkpoint.weather=SavedWeatherProfile.Capture(new WeatherDefinition(73,1440,1440,1440,1,1,1,1));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(checkpoint,world,out var restored,out reason),Is.True,reason);
            world=restored; host.ReplaceWorld(world,host.Coordinates);
            Assert.That(world.Bodies.TryReadPart(cloth,"hand:left",out var arm)&&arm.Dressed,Is.True);
            host.SetEnvironmentInputs(new EnvironmentStepInputs(20,70));
            host.SetSimulationSpeed(1);
            until=Time.realtimeSinceStartupAsDouble+1;
            while(Time.realtimeSinceStartupAsDouble<until)yield return null;
            Assert.That(world.Weather.Kind,Is.EqualTo(WeatherKind.Rain));
            host.SetSimulationSpeed(0);
            capture(EvidencePath("details-rain-wide.png"));
            var field=(Texture2D)Shader.GetGlobalTexture("_DungeonSurfaceDetails");
            Assert.That(field,Is.Not.Null);
            Assert.That(field.GetPixel(4,9).r,Is.GreaterThan(.5f));
            Assert.That(field.GetPixel(14,9).r,Is.LessThan(.01f),"Real roof must shelter indoor floor.");
            camera.orthographicSize=2.5f;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(5,9.8f,-10));
            string folder=EvidencePath("detail-walk-frames");Directory.CreateDirectory(folder);
            using var trace=new StreamWriter(EvidencePath("detail-walk.tsv"));
            trace.WriteLine("frame\trealtime\tminute\tx\ttraces");
            int target=4,arrivals=0;
            Assert.That(world.CharacterOrderCommands.TryIssue(cloth,new OrderTarget("tactics",target+":9","move"),out reason),Is.True,reason);
            host.SetSimulationSpeed(1);
            double start=Time.realtimeSinceStartupAsDouble;
            int maximumTraces=0;
            for(int frame=0;frame<160;frame++)
            {
                while(Time.realtimeSinceStartupAsDouble<start+frame*.05)yield return null;
                Assert.That(world.Construction.Workforce.TryReadWorker(cloth,out var worker),Is.True);
                if(worker.Cell.X==target)
                {
                    arrivals++;target=target==4?7:4;
                    Assert.That(world.CharacterOrderCommands.TryIssue(cloth,new OrderTarget("tactics",target+":9","move"),out reason),Is.True,reason);
                }
                capture(Path.Combine(folder,frame.ToString("D4")+".png"));
                var traces=host.GetComponentsInChildren<MeshFilter>().First(m=>m.name=="Surface contact traces").sharedMesh.vertexCount;
                maximumTraces=Math.Max(maximumTraces,traces);
                trace.WriteLine($"{frame}\t{Time.realtimeSinceStartupAsDouble:R}\t{world.Calendar.Minute}\t{worker.Cell.X}\t{traces}");
                yield return null;
            }
            host.SetSimulationSpeed(0);
            Assert.That(arrivals,Is.GreaterThan(0));
            Assert.That(maximumTraces,Is.GreaterThan(0),"Actual walking must create contact decals.");
            capture(EvidencePath("details-wet-footprints.png"));
            report.WriteLine($"PASS outdoor wetness / roof shelter / actual walking arrivals={arrivals}, trace vertices={maximumTraces}; bandage visual fixture uses validated saved treatment, treatment itself covered by public contracts.");report.Flush();
            foreach(var slot in new[]{"cloth","vase"}) Assert.That(world.Facilities.TryRemoveAttachment("surface-light-table",slot),Is.True);
            for(int i=0;i<4;i++)yield return null;
            camera.orthographicSize=2.7f;camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(14.5f,10,-10));
            capture(EvidencePath("details-furnishings-removed.png"));
            report.WriteLine("PASS actual attachment removal; no simulated personal ownership. Visual residue is session-only and resets on world reload.");
        }
    }
}
