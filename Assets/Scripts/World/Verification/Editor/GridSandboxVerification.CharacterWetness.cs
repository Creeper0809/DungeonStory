using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.CharacterOrders;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureCharacterWetness(GridWorld world,Camera camera,Action<string> capture,string armored,string thin)
        {
            using var report=new StreamWriter(EvidencePath("wetness.txt"));
            using var trace=new StreamWriter(EvidencePath("wetness.tsv"));
            trace.WriteLine("stage\tframe\trealtime\tskin\tfabric\thair\tdropQuads");
            bool waterDetails=System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WATER_DETAILS")=="1";
            int rainDropFrames=0,indoorDropFrames=0;
            var save=GridWorldPersistence.Capture(world);
            save.calendar.elapsedSeconds=100;
            save.weather=SavedWeatherProfile.Capture(new WeatherDefinition(73,1440,1440,1440,1,1,1,1));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,world,out world,out var error),Is.True,error);
            foreach(string actor in new[]{armored,thin}) Assert.That(world.Appearance.TryDye(actor,CharacterDyes.Original,out _),Is.True);
            var startingEquipment = world.EquipmentQuery.ReadLoadout(thin).Select(item=>item.Instance).ToArray();
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            host.SetEnvironmentInputs(new EnvironmentStepInputs(20,70));
            camera.orthographicSize=3.5f;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(8,10,-10));
            for(int i=0;i<4;i++)yield return null;
            capture(EvidencePath("dry.png"));
            var initial=ReadWet();Assert.That(initial,Is.EqualTo(Vector3.zero));
            if(waterDetails)Assert.That(ReadDrops(),Is.Zero,"Dry actors must not emit water drops");
            host.SetSimulationSpeed(1);
            var film=Film("rain",15);while(film.MoveNext())yield return film.Current;
            capture(EvidencePath("soaked.png"));
            Assert.That(ReadWet().y,Is.GreaterThan(.95f));
            if(waterDetails)Assert.That(rainDropFrames,Is.GreaterThan(20),"Actual falling droplets in rain");
            report.WriteLine("PASS real rain fills skin/fabric/hair shader channels; stationary mesh updates.");report.Flush();
            foreach(var row in new[]{(armored,12),(thin,14)})
                Assert.That(world.CharacterOrderCommands.TryIssue(row.Item1,new OrderTarget("tactics",row.Item2+":9","move"),out var reason),Is.True,reason);
            film=Film("enter",13);while(film.MoveNext())yield return film.Current;
            foreach(var actor in new[]{armored,thin})
                Assert.That(world.Construction.Workforce.TryReadWorker(actor,out var worker)&&worker.Cell.X>=12,Is.True,"Actual indoor arrival");
            capture(EvidencePath("sheltered.png"));
            var inside=ReadWet();
            Assert.That(inside.y,Is.GreaterThan(inside.x),"Skin dries sooner than fabric");
            film=Film("drying",30);while(film.MoveNext())yield return film.Current;
            host.SetSimulationSpeed(0);capture(EvidencePath("dried.png"));
            Assert.That(ReadWet(),Is.EqualTo(Vector3.zero));
            if(waterDetails)
            {
                Assert.That(indoorDropFrames,Is.GreaterThan(5),"Remaining water drips under shelter while drying");
                Assert.That(ReadDrops(),Is.Zero,"Dry actors stop dripping");
                report.WriteLine($"PASS water drops: {rainDropFrames} rain frames and {indoorDropFrames} indoor-drying frames, none when dry.");
            }
            Assert.That(world.Weather.Kind,Is.EqualTo(WeatherKind.Rain));
            Assert.That(world.EquipmentQuery.ReadLoadout(thin).Select(item=>item.Instance),Is.EqualTo(startingEquipment));
            report.WriteLine("PASS both actual residents move under roof and dry while rain continues. Skin dries before cloth. Clothes/inventory unchanged.");
            report.Flush();
            // Compare actual composed endpoints before/after removing the real undergarment.
            // Pixels covered identically in the dry shirt must change in its wet endpoint.
            var withUnderwear=ReadEndpoints();
            var underwear=world.EquipmentQuery.ReadLoadout(thin).Single(item=>item.Definition.Id=="gear:underwear");
            Assert.That(world.EquipmentQuery.ReadLoadout(thin).Any(item=>item.Definition.Id=="gear:bra"),Is.False);
            using var composer=new CharacterAppearanceComposer(Resources.Load<CharacterAppearanceCatalogSO>("EquipmentAppearanceCatalog"));
            Assert.That(world.Appearance.TryRead(thin,out var appearance),Is.True);
            var style=composer.Style(appearance);
            Assert.That(style,Is.Not.Null);
            Assert.That(style.WetSurfaceCount("gear:underwear"),Is.EqualTo(2));
            Assert.That(Enumerable.Range(0,2).Select(i=>style.WetSurfaceKey("gear:underwear",i)),Is.EquivalentTo(new[]{"upper","lower"}));
            Assert.That(world.Equipment.TryUnequip(thin,underwear.Instance,out var unequipReason),Is.True,unequipReason);
            Assert.That(world.EquipmentQuery.ReadLoadout(thin).Any(item=>item.Definition.Id=="gear:underwear"),Is.False);
            for(int i=0;i<4;i++) yield return null;
            var withoutUnderwear=ReadEndpoints();
            int transmitted=0;
            for(int i=0;i<withUnderwear.dry.Length;i++)
                if(withUnderwear.dry[i].a>=128 && withUnderwear.dry[i].Equals(withoutUnderwear.dry[i]) &&
                    (withUnderwear.wet[i].r!=withoutUnderwear.wet[i].r || withUnderwear.wet[i].g!=withoutUnderwear.wet[i].g || withUnderwear.wet[i].b!=withoutUnderwear.wet[i].b)) transmitted++;
            Assert.That(transmitted,Is.GreaterThan(8),"Actual underwear must affect wet cloth hidden by the opaque dry shirt.");
            report.WriteLine($"PASS actual underwear affects {transmitted} covered source pixels in the wet endpoint while their dry appearance stays identical.");report.Flush();
            (Color32[] dry,Color32[] wet) ReadEndpoints()
            {
                Assert.That(world.Construction.Workforce.TryReadWorker(thin,out var worker),Is.True);
                float target=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(worker.Cell.X+.5f,worker.Cell.Y,0)).x;
                foreach(var filter in host.GetComponentsInChildren<MeshFilter>())
                {
                    if(filter.name!="Layered characters") continue;
                    var mesh=filter.sharedMesh;var vertices=mesh.vertices;var uv=mesh.uv;
                    int best=-1;float distance=float.MaxValue;
                    for(int i=0;i<vertices.Length;i+=4)
                    {
                        float x=0;for(int j=0;j<4;j++)x+=filter.transform.TransformPoint(vertices[i+j]).x*.25f;
                        if(Mathf.Abs(x-target)<distance){distance=Mathf.Abs(x-target);best=i;}
                    }
                    if(best<0)continue;
                    var materials=filter.GetComponent<MeshRenderer>().sharedMaterials;
                    for(int s=0;s<mesh.subMeshCount;s++)
                    {
                        if(!mesh.GetIndices(s).Contains(best))continue;
                        var dry=(Texture2D)materials[s].mainTexture;var wet=(Texture2D)materials[s].GetTexture("_WetMap");
                        int x=Mathf.FloorToInt(uv[best].x*dry.width/128)*128;
                        int y=Mathf.FloorToInt(uv[best].y*dry.height/128)*128;
                        // UV corner may lie on the tile's upper edge; use the quad centre.
                        Vector2 center=Vector2.zero;for(int j=0;j<4;j++)center+=uv[best+j]*.25f;
                        x=Mathf.FloorToInt(center.x*dry.width/128)*128;y=Mathf.FloorToInt(center.y*dry.height/128)*128;
                        return(dry.GetPixels(x,y,128,128).Select(c=>(Color32)c).ToArray(),wet.GetPixels(x,y,128,128).Select(c=>(Color32)c).ToArray());
                    }
                }
                throw new InvalidOperationException("Missing actual character atlas endpoint.");
            }
            Vector3 ReadWet()
            {
                var channels=new List<Vector3>();var maximum=Vector3.zero;
                foreach(var mesh in host.GetComponentsInChildren<MeshFilter>())
                {
                    if(mesh.name!="Layered characters")continue;
                    mesh.sharedMesh.GetUVs(2,channels);
                    foreach(var value in channels) maximum=Vector3.Max(maximum,value);
                }
                return maximum;
            }
            int ReadDrops()
            {
                int quads=0;
                foreach(var filter in host.GetComponentsInChildren<MeshFilter>())
                    if(filter.name=="Character water drops" && filter.GetComponent<MeshRenderer>().enabled)
                        quads+=(int)filter.sharedMesh.GetIndexCount(0)/6;
                return quads;
            }
            IEnumerator Film(string stage,int seconds)
            {
                string folder=EvidencePath(stage+"-frames");Directory.CreateDirectory(folder);
                double start=Time.realtimeSinceStartupAsDouble;
                for(int frame=0;frame<seconds*20;frame++)
                {
                    while(Time.realtimeSinceStartupAsDouble<start+frame*.05)yield return null;
                    if(stage=="enter") camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(
                        new Vector3(Mathf.Lerp(8,10.5f,Mathf.Clamp01(frame/160f)),10,-10));
                    capture(Path.Combine(folder,frame.ToString("D4")+".png"));
                    var wet=ReadWet();int dropQuads=ReadDrops();
                    if(dropQuads>0){if(stage=="rain")rainDropFrames++;if(stage=="drying")indoorDropFrames++;}
                    trace.WriteLine($"{stage}\t{frame}\t{Time.realtimeSinceStartupAsDouble:R}\t{wet.x:R}\t{wet.y:R}\t{wet.z:R}\t{dropQuads}");
                    yield return null;
                }
                trace.Flush();
            }
        }
    }
}
