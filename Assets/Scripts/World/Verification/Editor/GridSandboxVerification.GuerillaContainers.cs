using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Expeditions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool GuerillaContainersOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_GUERILLA_PLAY") == "1";
        private static IEnumerable CaptureGuerillaContainers()
        {
            var checks=new List<string>();
            foreach(var type in new[]{typeof(GuerillaContainerTests),typeof(GuerillaProductTransferTests)}) checks.AddRange(RunContractFixture(type));
            File.WriteAllLines(EvidencePath("guerilla-contracts.txt"),checks);
            foreach(var check in checks)if(check.StartsWith("FAIL ",StringComparison.Ordinal))throw new InvalidOperationException(check);
            var world=GuerillaContainerTests.CreateWorld();
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            yield return null;
            var document=host.GetComponent<UIDocument>();var root=document.rootVisualElement;
            void Click(string name)
            {
                var button=root.Q<Button>(name);Assert.That(button,Is.Not.Null,name);Assert.That(button.enabledInHierarchy,Is.True,name);
                using var submit=NavigationSubmitEvent.GetPooled();submit.target=button;button.SendEvent(submit);
            }
            // Loading an active siege already opens its fortress. Do not toggle back to the region map.
            if(root.Q<Button>("campaign-enter-site").text=="요새로 이동") Click("campaign-enter-site");
            yield return null;Click("campaign-resident-"+GuerillaContainerTests.Actor);
            capturedPanel=document.panelSettings;previousUiTarget=capturedPanel.targetTexture;
            uiTarget=new RenderTexture(2560,1440,24,RenderTextureFormat.ARGB32);uiTarget.Create();capturedPanel.targetTexture=uiTarget;
            var camera=host.WorldCamera;var cameraTarget=camera.targetTexture;camera.targetTexture=uiTarget;
            var overlay=new Label{enableRichText=false};
            overlay.style.position=Position.Absolute;overlay.style.left=24;overlay.style.top=54;overlay.style.width=1700;overlay.style.height=110;
            var sample=root.Q<Label>("campaign-title");overlay.style.unityFontDefinition=sample.resolvedStyle.unityFontDefinition;
            overlay.style.unityFont=sample.resolvedStyle.unityFont;overlay.style.fontSize=22;overlay.style.whiteSpace=WhiteSpace.Normal;
            overlay.style.color=Color.white;overlay.style.backgroundColor=new Color(.025f,.06f,.08f,.95f);overlay.style.paddingLeft=16;overlay.style.paddingTop=12;overlay.pickingMode=PickingMode.Ignore;root.Add(overlay);
            var scaled=new RenderTexture(1280,720,0,RenderTextureFormat.ARGB32);scaled.Create();var pixels=new Texture2D(1280,720,TextureFormat.RGB24,false);
            var folder=EvidencePath("guerilla-film");Directory.CreateDirectory(folder);
            var trace=new List<string>{"frame\tunity_frame\trealtime\tphase\tcell\torder\tcarried\talarm\tcaptured"};
            string item=GuerillaContainerTests.Item(world),caption="잠입한 대원 선택 → 식량 상자 우클릭";
            double start=Time.realtimeSinceStartupAsDouble,due=start,inspect=start;
            bool ordered=false,restored=false,withdrew=false,sawHome=false;int carried=0,frame=0;double homeAt=0;
            host.SetSimulationSpeed(1);
            try
            {
                while(Time.realtimeSinceStartupAsDouble-start<28)
                {
                    double now=Time.realtimeSinceStartupAsDouble,t=now-start;
                    if(!ordered&&t>=1)
                    {
                        var cell=world.Campaign.Forts.Single(f=>f.Id==GuerillaContainerTests.Fort).Containers.Single(c=>c.Id=="pantry").Cell;
                        var screen=camera.WorldToScreenPoint(host.Coordinates.GetCellCenterWorld(cell));var panel=root.panel.visualTree.worldBound;
                        var point=new Vector2(panel.xMin+screen.x/uiTarget.width*panel.width,panel.yMin+(1-screen.y/uiTarget.height)*panel.height);
                        var viewport=root.Q("campaign-fortress-viewport");var target=root.panel.Pick(point);
                        Assert.That(target==viewport||target!=null&&viewport.Contains(target),Is.True,"Chest must be clickable in actual viewport.");
                        using(var click=ClickEvent.GetPooled(new Event{type=EventType.MouseUp,button=1,mousePosition=point})){click.target=target;target.SendEvent(click);}
                        Click("campaign-take-pantry-"+item);ordered=true;
                        Assert.That(world.Campaign.Members.Single(m=>m.Id==GuerillaContainerTests.Actor).Order,Is.EqualTo(ExpeditionOrder.TakeFromContainer));
                        caption="실제 우클릭 명령 · 경비 시야를 피해 상자로 이동";
                    }
                    if(ordered&&!restored&&t>=2.5)
                    {
                        world=HexCampaignTests.Reload(world);host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(1);restored=true;
                        yield return null;
                        if(root.Q<Button>("campaign-enter-site").text=="요새로 이동") Click("campaign-enter-site");
                        yield return null;
                        caption="이동 중 JSON 저장·복원 · 원래 상자와 수거 지시로 재개";
                    }
                    if(now>=inspect){inspect=now+.2;carried=GuerillaContainerTests.Carried(world,GuerillaContainerTests.Actor,item);}
                    if(carried>0&&!withdrew&&t>=10)
                    {
                        Assert.That(world.Campaign.AlarmRaised||world.Campaign.IsCaptured(GuerillaContainerTests.Fort),Is.False);
                        Click("campaign-withdraw");withdrew=true;caption="함락 없이 철수 · 가져온 식량을 든 채 실제 입구로 복귀";
                    }
                    if(withdrew&&world.Campaign.Phase==ExpeditionPhase.Home&&!sawHome)
                    {sawHome=true;homeAt=t;caption="본거지 귀환 · 적 요새는 미함락 · 가방 속 물품 유지";host.SetSimulationSpeed(0);}
                    if(overlay.parent==null)root.Add(overlay);overlay.BringToFront();
                    overlay.text=$"상자 잠입 수거  |  실제 1배속 · 20fps 녹화\n{caption}\n가방 식량 {carried}개   경보 {(world.Campaign.AlarmRaised?"발령":"없음")}   요새 함락 {(world.Campaign.IsCaptured(GuerillaContainerTests.Fort)?"예":"아니오")}";
                    if(now>=due)
                    {
                        due+=.05;if(due<now-.05)due=now+.05;
                        var previous=RenderTexture.active;RenderTexture.active=uiTarget;GL.Clear(true,true,camera.backgroundColor);
                        if(camera.enabled)RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=uiTarget});
                        RenderOffscreenPanels();Graphics.Blit(uiTarget,scaled);RenderTexture.active=scaled;
                        pixels.ReadPixels(new Rect(0,0,1280,720),0,0);pixels.Apply();
                        File.WriteAllBytes(Path.Combine(folder,(++frame).ToString("D4")+".png"),pixels.EncodeToPNG());RenderTexture.active=previous;
                        var member=world.Campaign.Members.FirstOrDefault(m=>m.Id==GuerillaContainerTests.Actor);
                        trace.Add(FormattableString.Invariant($"{frame}\t{Time.frameCount}\t{t:F6}\t{world.Campaign.Phase}\t{member.Cell}\t{member.Order}\t{carried}\t{world.Campaign.AlarmRaised}\t{world.Campaign.IsCaptured(GuerillaContainerTests.Fort)}"));
                    }
                    if(sawHome&&t>homeAt+2)break;
                    yield return null;
                }
                Assert.That(ordered&&restored&&withdrew&&sawHome,Is.True,"Film must include actual UI order, restoration, pickup and return.");Assert.That(carried,Is.GreaterThan(0));
                File.WriteAllLines(Path.Combine(folder,"frames.tsv"),trace);
                File.WriteAllText(EvidencePath("guerilla-final.json"),JsonUtility.ToJson(world.CaptureCheckpoint(false),true));
            }
            finally{camera.targetTexture=cameraTarget;overlay.RemoveFromHierarchy();UnityEngine.Object.DestroyImmediate(pixels);scaled.Release();UnityEngine.Object.DestroyImmediate(scaled);}
        }
    }
}
