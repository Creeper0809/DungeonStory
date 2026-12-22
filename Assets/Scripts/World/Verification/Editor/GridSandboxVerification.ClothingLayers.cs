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
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureClothingLayers(GridWorld world,Camera camera,Action<string> capture,string actor)
        {
            using var report=new StreamWriter(EvidencePath("clothing-layers.txt"));
            using var trace=new StreamWriter(EvidencePath("clothing-layers.tsv"));
            trace.WriteLine("stage\tframe\trealtime\tshirt\tunderwear-upper\tpants\tunderwear-lower\tworn");
            var save=GridWorldPersistence.Capture(world);save.calendar.elapsedSeconds=100;
            save.weather=SavedWeatherProfile.Capture(new WeatherDefinition(73,1440,1440,1440,1,1,1,1));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,world,out world,out var error),Is.True,error);
            Assert.That(world.Appearance.TryDye(actor,CharacterDyes.Original,out _),Is.True);
            var items=world.EquipmentQuery.ReadLoadout(actor).ToDictionary(i=>i.Definition.Id,i=>i.Instance);
            Assert.That(items.ContainsKey("gear:underwear"),Is.True);
            Assert.That(items.ContainsKey("gear:bra"),Is.False,"One real undergarment owns both surfaces.");
            using var composer=new CharacterAppearanceComposer(Resources.Load<CharacterAppearanceCatalogSO>("EquipmentAppearanceCatalog"));
            Assert.That(world.Appearance.TryRead(actor,out var appearance),Is.True);
            var style=composer.Style(appearance);
            Assert.That(style,Is.Not.Null);
            Assert.That(style.WetSurfaceCount("gear:underwear"),Is.EqualTo(2));
            Assert.That(Enumerable.Range(0,2).Select(i=>style.WetSurfaceKey("gear:underwear",i)),Is.EquivalentTo(new[]{"upper","lower"}));
            string underwearInstance=items["gear:underwear"];
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            host.SetEnvironmentInputs(new EnvironmentStepInputs(20,70));
            camera.orthographicSize=2.7f;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(6,10,-10));
            for(int i=0;i<12;i++)yield return null;
            var root=host.GetComponent<UIDocument>().rootVisualElement;
            Click("colonist-"+actor);Click("inspect-tab-equipment");
            for(int i=0;i<8;i++)yield return null;
            Assert.That(root.Q("equipment-list-toggle"), Is.Null);
            for (int i = 0; i < 6; i++) yield return null;
            Assert.That(root.Q("equipment-slots").worldBound.width, Is.Positive);
            capture(EvidencePath("dry.png"));
            host.SetSimulationSpeed(1);
            // The waistband covers the lower shirt too; allow the actually exposed area to soak.
            var film=Film("covered-rain",16);while(film.MoveNext())yield return film.Current;
            float braCovered=Read("gear:underwear","upper"),briefsCovered=Read("gear:underwear","lower");
            Assert.That(Read("gear:shirt"),Is.GreaterThan(.8f));
            Assert.That(braCovered,Is.LessThan(Read("gear:shirt")*.65f));
            Assert.That(briefsCovered,Is.LessThan(Read("gear:trousers")*.65f));
            report.WriteLine($"PASS covered rain: shirt={Read("gear:shirt"):F3}, underwear-upper={braCovered:F3}, trousers={Read("gear:trousers"):F3}, underwear-lower={briefsCovered:F3}");report.Flush();
            if(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_WET_BEADS")=="1")
            {
                film=Film("bead-variation",12);while(film.MoveNext())yield return film.Current;
                host.SetSimulationSpeed(0);
                yield return null;
                var materials=host.GetComponentsInChildren<MeshRenderer>()
                    .Where(r=>r.name=="Layered characters").SelectMany(r=>r.sharedMaterials)
                    .Where(m=>m && m.shader.name=="DungeonStory/World/LayeredCharacter").Distinct().ToArray();
                Assert.That(materials.Length,Is.GreaterThan(0));
                float[] phases=materials.Select(m=>m.GetFloat("_CharacterWetTime")).ToArray();
                capture(EvidencePath("paused-before.png"));
                yield return new WaitForSecondsRealtime(.6f);
                for(int i=0;i<materials.Length;i++)Assert.That(materials[i].GetFloat("_CharacterWetTime"),Is.EqualTo(phases[i]));
                capture(EvidencePath("paused-after.png"));
                report.WriteLine("PASS wet bead visual capture: fully clothed, 12 seconds at 1x/20fps; shader clock unchanged while paused.");
                report.Flush();
                yield break;
            }
            Remove("gear:shirt");
            film=Film("shirt-off",5);while(film.MoveNext())yield return film.Current;
            Assert.That(Read("gear:underwear","upper"),Is.GreaterThan(braCovered+.2f));
            Assert.That(Read("gear:underwear","lower"),Is.LessThan(Read("gear:underwear","upper")));
            Remove("gear:trousers");
            film=Film("trousers-off",4);while(film.MoveNext())yield return film.Current;
            Assert.That(Read("gear:underwear","lower"),Is.GreaterThan(briefsCovered+.2f));
            report.WriteLine("PASS the same underwear item has independently soaked upper/lower surfaces after their own covering garment is removed.");report.Flush();
            Assert.That(world.EquipmentQuery.ReadLoadout(actor).Single(i=>i.Definition.Id=="gear:underwear").Instance,Is.EqualTo(underwearInstance));
            Remove("gear:underwear");
            Assert.That(Read("gear:underwear","upper"),Is.EqualTo(-1));
            Assert.That(Read("gear:underwear","lower"),Is.EqualTo(-1));
            film=Film("underwear-off",3);while(film.MoveNext())yield return film.Current;
            Assert.That(world.Equipment.TryRequestEquip(actor,underwearInstance,out var reason),Is.True,reason);
            Assert.That(world.Equipment.TryCancelEquipOrder(actor,out reason),Is.True,reason);
            Assert.That(Worn("gear:underwear"),Is.False);
            report.WriteLine("PASS one real underwear item removes both independently soaked surfaces; equip request/cancel leaves that same item unworn.");report.Flush();
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,false,out reason),Is.True,reason);
            foreach(string id in new[]{"gear:underwear","gear:trousers","gear:shirt"})
            {
                Assert.That(world.Equipment.TryRequestEquip(actor,items[id],out reason),Is.True,reason);
                film=Film("wear-"+id.Substring(5),3);while(film.MoveNext())yield return film.Current;
                Assert.That(Worn(id),Is.True,"Actual resident equip work: "+id);
            }
            Assert.That(world.CharacterOrderCommands.TrySetDrafted(actor,true,out reason),Is.True,reason);
            Assert.That(world.CharacterOrderCommands.TryIssue(actor,new OrderTarget("tactics","14:9","move"),out reason),Is.True,reason);
            film=Film("indoors",13);while(film.MoveNext())yield return film.Current;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(12,10,-10));
            Assert.That(world.Construction.Workforce.TryReadWorker(actor,out var worker)&&worker.Cell.X>=12,Is.True);
            // The shirt can already be dry after waiting in the bag; compare the remaining water film.
            float beforeDry=Read("gear:shirt")+Read("gear:underwear","upper")+Read("gear:trousers")+Read("gear:underwear","lower");
            Assert.That(beforeDry,Is.GreaterThan(0));
            film=Film("drying",12);while(film.MoveNext())yield return film.Current;
            Assert.That(Read("gear:shirt")+Read("gear:underwear","upper")+Read("gear:trousers")+Read("gear:underwear","lower"),Is.LessThan(beforeDry));
            var before=world.EquipmentQuery.ReadLoadout(actor).Select(i=>i.Instance).OrderBy(i=>i).ToArray();
            save=GridWorldPersistence.Capture(world);
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,world,out var restored,out error),Is.True,error);
            Assert.That(restored.EquipmentQuery.ReadLoadout(actor).Select(i=>i.Instance).OrderBy(i=>i),Is.EqualTo(before));
            Assert.That(before,Is.EquivalentTo(items.Values));
            report.WriteLine("PASS one underwear item with two surfaces re-equipped by actual resident work; indoor drying; save/restore retains exactly the original equipped instance IDs. Cosmetic water film resets with the view.");
            host.SetSimulationSpeed(0);capture(EvidencePath("finished.png"));report.Flush();

            bool Worn(string id)=>world.EquipmentQuery.ReadLoadout(actor).Any(i=>i.Instance==items[id]);
            void Click(string name)
            {var button=root.Q<Button>(name);Assert.That(button,Is.Not.Null,name);Assert.That(button.enabledInHierarchy,Is.True,name);using var submit=NavigationSubmitEvent.GetPooled();submit.target=button;button.SendEvent(submit);}
            void Remove(string id)
            {Click("gear-slot-"+items[id]);Click("gear-remove");Assert.That(Worn(id),Is.False);}
            float Read(string id,string surface="")
            {
                var loadout=world.EquipmentQuery.ReadLoadout(actor);int slot=-1,channel=3;
                for(int i=0;i<loadout.Count;i++)
                {
                    string definition=loadout[i].Definition.Id;
                    int count=style.WetSurfaceCount(definition);
                    if(definition==id)
                    {
                        for(int j=0;j<count;j++)if(style.WetSurfaceKey(definition,j)==surface)slot=channel+j;
                        if(slot<0)throw new InvalidOperationException("Missing actual garment surface: "+id+"/"+surface);
                        break;
                    }
                    channel+=count;
                }
                if(slot<0)return -1;
                Assert.That(world.Construction.Workforce.TryReadWorker(actor,out var person),Is.True);
                float target=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(person.Cell.X+.5f,person.Cell.Y,0)).x;
                foreach(var filter in host.GetComponentsInChildren<MeshFilter>())
                {
                    if(filter.name!="Layered characters")continue;
                    var mesh=filter.sharedMesh;var vertices=mesh.vertices;var channels=new List<Vector4>();mesh.GetUVs(2,channels);
                    int best=-1;float distance=float.MaxValue;
                    for(int i=0;i<channels.Count;i+=4)
                    {
                        float x=0;for(int j=0;j<4;j++)x+=filter.transform.TransformPoint(vertices[i+j]).x*.25f;
                        if(Mathf.Abs(x-target)<distance){distance=Mathf.Abs(x-target);best=i;}
                    }
                    if(best<0)continue;
                    foreach(var material in filter.GetComponent<MeshRenderer>().sharedMaterials)
                    {
                        var map=material.GetTexture("_GarmentWetness") as Texture2D;
                        if(map)return map.GetPixel(slot,Mathf.FloorToInt(channels[best].w)).r;
                    }
                }
                throw new InvalidOperationException("Missing actual garment shader lookup");
            }
            IEnumerator Film(string stage,int seconds)
            {
                string folder=EvidencePath(stage+"-frames");Directory.CreateDirectory(folder);
                double start=Time.realtimeSinceStartupAsDouble;
                for(int frame=0;frame<seconds*20;frame++)
                {
                    while(Time.realtimeSinceStartupAsDouble<start+frame*.05)yield return null;
                    if(stage=="indoors")camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(Mathf.Lerp(6,12,Mathf.Clamp01(frame/200f)),10,-10));
                    capture(Path.Combine(folder,frame.ToString("D4")+".png"));
                    trace.WriteLine($"{stage}\t{frame}\t{Time.realtimeSinceStartupAsDouble:R}\t{Read("gear:shirt"):R}\t{Read("gear:underwear","upper"):R}\t{Read("gear:trousers"):R}\t{Read("gear:underwear","lower"):R}\t{string.Join(",",world.EquipmentQuery.ReadLoadout(actor).Select(i=>i.Definition.Label))}");
                    yield return null;
                }
                capture(EvidencePath(stage+".png"));trace.Flush();
                foreach(var label in root.Q("equipment-slots").Query<Label>().ToList())
                    report.WriteLine($"UI {stage}: {label.text} bounds={label.worldBound} display={label.resolvedStyle.display} visible={label.resolvedStyle.visibility} opacity={label.resolvedStyle.opacity}");
                report.Flush();
            }
        }
    }
}
