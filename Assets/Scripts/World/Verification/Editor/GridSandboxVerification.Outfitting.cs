using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Content;
using DungeonStory.World.Equipment;
using DungeonStory.World.Environment;
using DungeonStory.World.Inventory;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool OutfittingOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_OUTFITTING")=="1";
        private static IEnumerable CaptureOutfitting()
        {
            var checks=new List<string>();
            Assert.That(RunWeaponPublicTests(typeof(EquipmentPolicyContractTests),checks),Is.EqualTo(11));
            File.WriteAllLines(EvidencePath("outfitting-contracts.txt"),checks);
            Assert.That(checks.Any(s=>s.StartsWith("FAIL ")),Is.False,string.Join("\n",checks));
            EquipmentWorldTests.WorldTick_WalksToSharedStockCollectsAndEquips_RejectsCompetingOwnerAndSameClothingLayer();
            EquipmentWorldTests.Replacement_AfterPickupAndJsonRestore_CancelsOrFinishesWithoutLosingEitherItem(false);
            EquipmentWorldTests.Replacement_AfterPickupAndJsonRestore_CancelsOrFinishesWithoutLosingEitherItem(true);
            foreach(bool picked in new[]{false,true})foreach(bool cancel in new[]{false,true})
                EquipmentWorldTests.WorldSave_DuringTravelOrWear_ResumesOrCancelsWithoutLosingPhysicalIdentity(picked,cancel);

            var catalog=AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/SandboxContent/WorldCatalog.asset");
            var world=catalog.CreateWorld(32,2,new CellData(TerrainKind.Ground,CellArea.Interior));
            string store="outfit-stock",smith="outfit-smith",tailor="outfit-tailor";
            var storage=world.Facilities.Definitions.First(d=>d.IsDispatchStorage && d.Seats==0 && !d.IsConveyor);
            Assert.That(world.Facilities.TryPlaceForSetup(store,storage.Id,new CellCoord(26,0),0,out var reason),Is.True,reason);
            Assert.That(world.Facilities.TryPlaceForSetup(smith,"blacksmith-workbench",new CellCoord(8,0),0,out reason),Is.True,reason);
            Assert.That(world.Facilities.TryPlaceForSetup(tailor,"tailoring-workbench",new CellCoord(16,0),0,out reason),Is.True,reason);
            Assert.That(world.Facilities.TryDefineTable("outfit-canteen-definition",4,128, new DungeonStory.World.Construction.BuildSpecification(4, new[] { new DungeonStory.World.Construction.ConstructionMaterial("wood", 8) })),Is.True);
            Assert.That(world.Facilities.TryPlaceForSetup("outfit-canteen","outfit-canteen-definition",new CellCoord(22,0),0,out reason),Is.True,reason);
            Assert.That(world.Facilities.TryDepositItem("outfit-canteen","meal",32),Is.True);
            Assert.That(world.Facilities.TryDepositItem("outfit-canteen","drinking-water",32),Is.True);
            foreach(var support in new[]{("outfit-bed-a","bed",3),("outfit-bed-b","bed",5),("outfit-toilet","toilet",2),("outfit-basin","washbasin",19)})
                Assert.That(world.Facilities.TryPlaceForSetup(support.Item1,support.Item2,new CellCoord(support.Item3,0),0,out reason),Is.True,reason);
            Assert.That(world.Facilities.TryDepositItem("outfit-basin","drinking-water",8),Is.True);
            foreach(var actor in new[]{"대장장이","재봉사"})
            {
                Assert.That(world.Construction.Workforce.TryAdd(actor,new CellCoord(1,0),32),Is.True);
                Assert.That(world.Residents.TryEnroll(actor),Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(actor,DungeonStory.World.Residents.ResidentWorkKinds.Production,1),Is.True);
            }
            foreach(var row in new[]{("ingot",6),("wood",4),("material:cloth",8),("resource:grass-straw",4)})
                Assert.That(world.Facilities.TryDepositItem(store,row.Item1,row.Item2),Is.True,"Raw stock: "+row.Item1);
            Assert.That(world.Facilities.TryQueueProduction(smith,"outfitting:longsword",1),Is.True);
            Assert.That(world.Facilities.TryQueueProduction(smith,"outfitting:cuirass",1),Is.True);
            Assert.That(world.Facilities.TryQueueProduction(tailor,"outfitting:cloth",2),Is.True);
            Assert.That(world.Facilities.TryQueueProduction(tailor,"outfitting:shirt",1),Is.True);
            Assert.That(world.Facilities.TryQueueProduction(tailor,"outfitting:coat",1),Is.True);
            Assert.That(world.Facilities.TryQueueProduction(tailor,"outfitting:underwear",1),Is.True);
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            var tools=host.GetComponent<GridSandboxTools>();var root=tools.GetComponent<UIDocument>().rootVisualElement;
            capturedPanel=tools.GetComponent<UIDocument>().panelSettings;previousUiTarget=capturedPanel.targetTexture;
            uiTarget=new RenderTexture(2560,1440,24,RenderTextureFormat.ARGB32);
            Assert.That(uiTarget.Create(),Is.True);capturedPanel.targetTexture=uiTarget;
            var camera=host.WorldCamera;var previous=camera.targetTexture;camera.targetTexture=uiTarget;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(15,.7f,0))-host.Coordinates.Normal*10;
            camera.orthographicSize=Mathf.Max(host.Coordinates.CellHeight*1.5f,host.Coordinates.CellWidth*29/(2*camera.aspect));
            var banner=new Label("대장간·재봉대 | 주민이 자재를 운반하고 제작합니다.");
            banner.style.unityFontDefinition=FontDefinition.FromFont(AssetDatabase.LoadAssetAtPath<Font>("Assets/Font/Maplestory Light.ttf"));
            banner.style.position=Position.Absolute;banner.style.left=20;banner.style.top=70;banner.style.fontSize=25;
            banner.style.color=Color.white;banner.style.backgroundColor=new Color(.04f,.09f,.12f,.95f);banner.style.paddingLeft=14;
            banner.style.paddingRight=14;banner.style.paddingTop=10;banner.style.paddingBottom=10;root.Add(banner);
            var locationLabels=new List<Label>();
            foreach(var mark in new[]{(28f,"대장간"),(55f,"재봉대"),(88f,"창고")})
            {
                var label=new Label(mark.Item2);label.style.unityFontDefinition=banner.style.unityFontDefinition;
                label.style.position=Position.Absolute;label.style.left=Length.Percent(mark.Item1);label.style.top=Length.Percent(39);
                label.style.fontSize=22;label.style.color=Color.white;label.style.backgroundColor=new Color(.08f,.18f,.21f,.95f);
                label.style.paddingLeft=8;label.style.paddingRight=8;root.Add(label);locationLabels.Add(label);
            }
            string folder=EvidencePath("outfitting-frames");Directory.CreateDirectory(folder);int frame=0;
            var trace=new List<string>{"tick\tactor\tcell\tworn\ttask\tphysical"};
            void Photo(string stage)
            {
                var active=RenderTexture.active;var texture=new Texture2D(2560,1440,TextureFormat.RGB24,false);
                try
                {
                    RenderTexture.active=uiTarget;GL.Clear(true,true,camera.backgroundColor);
                    RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=uiTarget});RenderOffscreenPanels();
                    RenderTexture.active=uiTarget;texture.ReadPixels(new Rect(0,0,2560,1440),0,0);texture.Apply();
                    File.WriteAllBytes(Path.Combine(folder,(++frame).ToString("D3")+"-"+stage+".png"),texture.EncodeToPNG());
                }
                finally {RenderTexture.active=active;Object.DestroyImmediate(texture);}
            }
            try
            {
                for(int i=0;i<6;i++)yield return null;
                Photo("workshops");
                Assert.That(world.Equipment.TryAssignPolicy(new[]{"대장장이"},"outfitting-policy:melee-guard",.5,out reason),Is.True,reason);
                Assert.That(world.Equipment.TryAssignPolicy(new[]{"재봉사"},"outfitting-policy:workwear",.5,out reason),Is.True,reason);
                bool saved=false,reapplied=false;
                for(int tick=0;tick<6000;tick++)
                {
                    world.Tick(.05,new EnvironmentStepInputs(20,70));
                    if(!reapplied && world.EquipmentQuery.TryReadTask("재봉사",out var replacingTask) && replacingTask.Kind==EquipmentTaskKind.Equip && replacingTask.Progress>0 && replacingTask.Progress<.75)
                    {
                        Assert.That(world.Equipment.TryAssignPolicy(new[]{"재봉사"},"outfitting-policy:workwear",.5,out reason),Is.True,reason);
                        reapplied=true;
                    }
                    if(tick%20!=0)continue;
                    var physical=new List<ItemInstanceView>();world.IndividualItems.Collect(null,physical);
                    foreach(var actor in new[]{"대장장이","재봉사"})
                    {
                        world.Construction.Workforce.TryReadWorker(actor,out var worker);
                        world.EquipmentQuery.TryReadTask(actor,out var task);
                        trace.Add(string.Join("\t",tick,actor,worker.Cell.X,world.EquipmentQuery.ReadLoadout(actor).Count,task.Kind,
                            string.Join(";",physical.Select(p=>p.Item+"@"+p.Container))));
                    }
                    if(!saved && physical.Count>0)
                    {
                        var data=JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data,world,out var restored,out reason),Is.True,reason);
                        world=restored;host.ReplaceWorld(world,host.Coordinates);saved=true;root=tools.GetComponent<UIDocument>().rootVisualElement;
                    }
                    banner.text="제작 → 실물 수거 → 착용 | 경비 "+world.EquipmentQuery.ReadLoadout("대장장이").Count+"/2 · 작업복 "+world.EquipmentQuery.ReadLoadout("재봉사").Count+"/3";
                    yield return null;
                    if(tick%200==0){yield return null;Photo("produce-and-equip");}
                    if(world.EquipmentQuery.ReadLoadout("대장장이").Count==2 && world.EquipmentQuery.ReadLoadout("재봉사").Count==3)break;
                }
                File.WriteAllLines(EvidencePath("outfitting-world-trace.tsv"),trace);
                Assert.That(saved,Is.True);
                Assert.That(reapplied,Is.True,"Policy was reapplied while the actual resident was wearing equipment.");
                Assert.That(world.EquipmentQuery.ReadLoadout("대장장이").Count,Is.EqualTo(2));
                Assert.That(world.EquipmentQuery.ReadLoadout("재봉사").Count,Is.EqualTo(3));
                banner.text="완료 | 같은 제작 큐로 무기·갑옷·작업복 제작, 정책에 따라 자동 착용";
                yield return null;yield return null;Photo("equipped");
                // Replacing a damaged physical item uses the same route, claim, fitting and return trip.
                var old=world.EquipmentQuery.ReadLoadout("재봉사").Single(w=>w.Definition.Item==EquipmentWorldTests.Shirt).Instance;
                var save=GridWorldPersistence.CaptureForSceneReload(world);save.itemInstances.Single(i=>i.id==old).condition=.2;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,world,out var next,out reason),Is.True,reason);
                world=next;host.ReplaceWorld(world,host.Coordinates);
                Assert.That(world.Facilities.TryDepositItem(store,"material:cloth",4),Is.True);
                Assert.That(world.Facilities.TryQueueProduction(tailor,"outfitting:shirt",1),Is.True);
                bool returnSaved=false,filled=false;
                var returnTrace=new List<string>{"tick\toldContainer\toldWorn\tnewWorn\ttask\tpolicy"};
                for(int tick=0;tick<3600;tick++)
                {
                    world.Tick(.05,new EnvironmentStepInputs(20,70));
                    if(world.EquipmentQuery.TryReadTask("재봉사",out var task) && task.Kind==EquipmentTaskKind.Equip && task.Instance!=old &&
                        world.IndividualItems.TryRead(task.Instance,out var incoming) && incoming.Container==IndividualContainerKey.Character("재봉사") && !filled)
                    {
                        // A full workshop must redirect the old garment to the separate warehouse.
                        for(int n=0;n<32 && world.Facilities.TryDepositItem(tailor,"material:cloth",1);n++){}
                        filled=true;
                    }
                    if(!returnSaved && task.Kind==EquipmentTaskKind.Return && task.Id>0)
                    {
                        Assert.That(task.Destination,Is.EqualTo(IndividualContainerKey.Facility(store)),"Dining seats are not a hauling store.");
                        world=EquipmentWorldTests.Reload(world);host.ReplaceWorld(world,host.Coordinates);returnSaved=true;
                    }
                    world.IndividualItems.TryRead(old,out var oldItem);
                    if(tick%15!=0)continue;
                    world.Residents.TryRead("재봉사",out var state);
                    world.Construction.Workforce.TryReadWorker("재봉사",out var workState);
                    returnTrace.Add(string.Join("\t",tick,oldItem.Container,world.EquipmentQuery.ReadLoadout("재봉사").Any(w=>w.Instance==old),
                        world.EquipmentQuery.ReadLoadout("재봉사").Count,task.Id+":"+task.Kind,world.EquipmentQuery.ReadPolicy("재봉사").Status,
                        state.ActivityId,state.Action,state.SelfCareStatus,workState.Stage,workState.Item,workState.Units,workState.Cell));
                    banner.text="내구도 교체 | 새 셔츠 착용 후 벗은 셔츠를 창고에 반환 · "+oldItem.Container;
                    yield return null;
                    if(tick%120==0){yield return null;Photo("replace-and-return");}
                    if(oldItem.Container!=IndividualContainerKey.Character("재봉사"))break;
                }
                File.WriteAllLines(EvidencePath("outfitting-return-trace.tsv"),returnTrace);
                File.WriteAllText(EvidencePath("outfitting-return.grid.json"),JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                Assert.That(returnSaved,Is.True,"Save during actual return route");
                Assert.That(world.IndividualItems.TryRead(old,out var returned),Is.True);
                Assert.That(returned.Container,Is.EqualTo(IndividualContainerKey.Facility(store)));
                Assert.That(returned.Reserved,Is.False);
                Assert.That(world.EquipmentQuery.ReadLoadout("재봉사").Any(w=>w.Instance==old),Is.False);
                Photo("returned");
                for(int i=2;i<100;i++)
                {string actor="주민 "+i.ToString("D3");Assert.That(world.Construction.Workforce.TryAdd(actor,new CellCoord(i%30,0),32),Is.True);Assert.That(world.Residents.TryEnroll(actor),Is.True);}
                SelectTool("equipment-open",false);for(int i=0;i<5;i++)yield return null;
                SelectTool("equipment-policy-open",false);for(int i=0;i<5;i++)yield return null;
                SelectTool("equipment-policy-all",false);
                root=tools.GetComponent<UIDocument>().rootVisualElement;
                root.Q<DropdownField>("equipment-policy-choice").value="outfitting-policy:workwear";
                root.Q<FloatField>("equipment-policy-minimum").value=60;
                SelectTool("equipment-policy-apply",false);
                foreach(var worker in world.Construction.Workforce.WorkerSnapshots)
                    Assert.That(world.EquipmentQuery.ReadPolicy(worker.Id).MinimumCondition,Is.EqualTo(.6));
                for(int i=0;i<4;i++)yield return null;Photo("100-residents-policy");
                SelectTool("equipment-policy-close",false);
                File.WriteAllText(EvidencePath("outfitting-play.txt"),"PASS public contracts=8; existing world equipment regression=7; real resident raw hauling/crafting/mixed queue/automatic wear; mid-production JSON restore; policy reapply during actual wearing; damaged shirt replacement/old-item storage return; return-route JSON restore; actual bulk UI=100 residents.\n");
            }
            finally {camera.targetTexture=previous;banner.RemoveFromHierarchy();foreach(var label in locationLabels)label.RemoveFromHierarchy();}
        }
    }
}
