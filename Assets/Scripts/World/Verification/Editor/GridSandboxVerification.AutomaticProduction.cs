using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Environment;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Production;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using static DungeonStory.Tests.WorldContracts.AutomaticProductionWorldTests;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool AutomaticProductionOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_AUTOMATIC_PRODUCTION")=="1";
        private static IEnumerable CaptureAutomaticProduction()
        {
            var checks=new List<string>();int count=0;
            foreach(var type in new[]{typeof(ProductionRefillContractTests),typeof(AutomaticProductionWorldTests),
                typeof(ProductionOrderTests),typeof(MixedProductionOrderTests),typeof(BuffetPlanTests),
                typeof(ProductionInterruptionTests),typeof(ProductionIncomingSpaceTests),typeof(ProductionBatchFailureTests),
                typeof(ProductionStockTests),typeof(IndividualProductionContractTests)})
            {
                int cases=RunWeaponPublicTests(type,checks);Assert.That(cases,Is.GreaterThan(0),type.Name);count+=cases;
                File.WriteAllLines(EvidencePath("automatic-production-contracts.txt"),checks);
            }
            Assert.That(checks.Any(s=>s.StartsWith("FAIL ")),Is.False,string.Join("\n",checks.Where(s=>s.StartsWith("FAIL "))));
            var world=MixedProductionOrderTests.CreateScene();host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            var tools=host.GetComponent<GridSandboxTools>();var document=tools.GetComponent<UIDocument>();var root=document.rootVisualElement;
            capturedPanel=document.panelSettings;previousUiTarget=capturedPanel.targetTexture;
            uiTarget=new RenderTexture(2560,1440,24,RenderTextureFormat.ARGB32);Assert.That(uiTarget.Create(),Is.True);capturedPanel.targetTexture=uiTarget;
            var camera=host.WorldCamera;var previous=camera.targetTexture;camera.targetTexture=uiTarget;
            camera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(8,.6f,0))-host.Coordinates.Normal*10;
            camera.orthographicSize=Mathf.Max(host.Coordinates.CellHeight*1.3f,host.Coordinates.CellWidth*21/(2*camera.aspect));
            var banner=new Label("자동 제작 | 재고가 시작량 이하가 되면 목표량까지 보충합니다.");
            banner.style.unityFontDefinition=FontDefinition.FromFont(AssetDatabase.LoadAssetAtPath<Font>("Assets/Font/Maplestory Light.ttf"));
            banner.style.position=Position.Absolute;banner.style.left=20;banner.style.top=70;banner.style.fontSize=25;
            banner.style.color=Color.white;banner.style.backgroundColor=new Color(.04f,.09f,.12f,.95f);banner.style.paddingLeft=14;
            banner.style.paddingRight=14;banner.style.paddingTop=10;banner.style.paddingBottom=10;root.Add(banner);
            string folder=EvidencePath("automatic-production-frames");Directory.CreateDirectory(folder);int frame=0;
            void Photo(string stage)
            {
                var active=RenderTexture.active;var texture=new Texture2D(2560,1440,TextureFormat.RGB24,false);
                try
                {
                    RenderTexture.active=uiTarget;GL.Clear(true,true,camera.backgroundColor);
                    RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=uiTarget});RenderOffscreenPanels();
                    RenderTexture.active=uiTarget;texture.ReadPixels(new Rect(0,0,2560,1440),0,0);texture.Apply();
                    File.WriteAllBytes(Path.Combine(folder,$"{frame++:D3}-{stage}.png"),texture.EncodeToPNG());
                }
                finally{RenderTexture.active=active;UnityEngine.Object.Destroy(texture);}
            }
            void Inspect()
            {Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(new CellCoord(8,0))),Is.True);SelectTool("facility-inspect");}
            try
            {
                yield return null;if(!root.Q("toolbar").ClassListContains("industry-active")){SelectTool("facility-panel");yield return null;}
                Inspect();for(int i=0;i<3;i++)yield return null;
                var choice=root.Q<DropdownField>("production-recipe-choice");choice.index=0;
                root.Q<IntegerField>("production-refill-start").value=0;root.Q<IntegerField>("production-refill-target").value=2;
                SelectTool("facility-production-refill-apply",false);
                Assert.That(Plan(world).Target,Is.EqualTo(2));yield return null;yield return null;Photo("ingot-plan");
                for(int tick=0;tick<400 && Plan(world).Ready<2;tick++)
                {
                    world.Tick(.1,new EnvironmentStepInputs(20,70));
                    if(tick%10!=0)continue;
                    banner.text=$"철 자동 제작 | 재고 {Plan(world).Ready} / 목표 2 · 생산 중 {Plan(world).InProgress} · 주민이 작업대를 사용합니다.";
                    yield return null;yield return null;Photo("resident-crafting-ingot");
                }
                Assert.That(Plan(world).Ready,Is.EqualTo(2));
                world=EquipmentWorldTests.Reload(world);host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
                yield return null;Inspect();yield return null;
                Assert.That(Plan(world).Ready,Is.EqualTo(2));
                banner.text="저장 복원 | 철 재고 2개·목표 2개 유지, 추가 생산 없음";yield return null;Photo("restored-target");
                choice.index=1;yield return null;
                root.Q<IntegerField>("production-refill-start").value=0;root.Q<IntegerField>("production-refill-target").value=4;
                SelectTool("facility-production-refill-apply",false);
                for(int tick=0;tick<400 && Plan(world,"kiln",MixedProductionOrderTests.StoneRecipe).Ready<4;tick++)
                {
                    world.Tick(.1,new EnvironmentStepInputs(20,70));if(tick%10!=0)continue;
                    var plan=Plan(world,"kiln",MixedProductionOrderTests.StoneRecipe);
                    banner.text=$"다른 품목도 같은 규칙 | 가공 석재 {plan.Ready} / 목표 4 · 한 배치 2개 · 생산 중 {plan.InProgress}";
                    yield return null;yield return null;Photo("resident-crafting-stone");
                }
                Assert.That(Plan(world,"kiln",MixedProductionOrderTests.StoneRecipe).Ready,Is.EqualTo(4));
                yield return null;Photo("multiple-products-filled");
                SelectTool("facility-production-refill-pause",false);
                Assert.That(Plan(world,"kiln",MixedProductionOrderTests.StoneRecipe).Paused,Is.True);
                banner.text="품목별 자동 보충 | 수동 주문과 함께 사용 · 일시중지와 저장 복원 지원";yield return null;yield return null;Photo("paused-plan");
                File.WriteAllText(EvidencePath("automatic-production.grid.json"),JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                checks.Add("PASS actual production UI: configure two recipes, resident station work, stop at target, JSON restoration, pause");
                File.WriteAllLines(EvidencePath("automatic-production-contracts.txt"),checks);
                File.WriteAllText(EvidencePath("automatic-production-play.txt"),"PASS public contract/integration cases="+count+"; actual UI, resident production, mixed recipes, target stops and restoration.\n");
            }
            finally{camera.targetTexture=previous;banner.RemoveFromHierarchy();}
        }
    }
}
