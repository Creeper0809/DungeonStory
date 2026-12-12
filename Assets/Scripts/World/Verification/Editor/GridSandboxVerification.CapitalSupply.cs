using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Expeditions;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool CapitalSupplyOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CAPITAL_PLAY") == "1";
        private static IEnumerable CaptureCapitalSupply()
        {
            var checks = new List<string>(RunContractFixture(typeof(CapitalSupplyTests)));
            File.WriteAllLines(EvidencePath("capital-supply-contracts.txt"), checks);
            if (checks.Any(c => c.StartsWith("FAIL ", StringComparison.Ordinal))) throw new InvalidOperationException("Capital supply public contracts failed.");
            var world = CapitalSupplyTests.CreateWorld(raids: true);
            host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(1);
            yield return null; SelectTool("world-map-open", false);
            var document = host.GetComponent<UIDocument>();
            capturedPanel = document.panelSettings; previousUiTarget = capturedPanel.targetTexture;
            uiTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32);
            if (!uiTarget.Create()) throw new InvalidOperationException("Cannot create capital supply capture target.");
            capturedPanel.targetTexture = uiTarget;
            var overlay = new Label { name = "capital-supply-film", enableRichText = false };
            overlay.style.position = Position.Absolute; overlay.style.left = 24; overlay.style.right = 24; overlay.style.top = 55;
            var sample = document.rootVisualElement.Q<Label>("campaign-title");
            overlay.style.unityFontDefinition = sample.resolvedStyle.unityFontDefinition; overlay.style.unityFont = sample.resolvedStyle.unityFont;
            overlay.style.whiteSpace = WhiteSpace.Normal; overlay.style.height = 142;
            overlay.style.unityTextAlign = TextAnchor.UpperLeft; overlay.style.fontSize = 19;
            overlay.style.color = Color.white; overlay.style.backgroundColor = new Color(.025f,.06f,.08f,.96f);
            overlay.style.paddingLeft = 22; overlay.style.paddingTop = 14; overlay.pickingMode = PickingMode.Ignore;
            document.rootVisualElement.Add(overlay);
            var scaled = new RenderTexture(1280,720,0,RenderTextureFormat.ARGB32); scaled.Create();
            var pixels = new Texture2D(1280,720,TextureFormat.RGB24,false); var frames = new List<byte[]>();
            var trace = new List<string> { "frame\tunity_frame\trealtime\tphase\tbasic\telite\tsiege\tbasic_departures\telite_departures\tsiege_departures\tdelivered\tblocked\tentered" };
            var departures = new[] { new HashSet<string>(), new HashSet<string>(), new HashSet<string>() };
            var programs = new[] { CapitalSupplyTests.Basic, CapitalSupplyTests.Elite, CapitalSupplyTests.Siege };
            var views = new FortRecruitmentView[3];
            double start = Time.realtimeSinceStartupAsDouble, due = start, inspect = start;
            bool sent = false, restored = false, withdrawn = false;
            string phaseName = "정상 보급 · 실제 호송대가 정예·공성 무기를 운반";
            try
            {
                while (Time.realtimeSinceStartupAsDouble - start < 30)
                {
                    double now = Time.realtimeSinceStartupAsDouble, t = now-start;
                    if (!sent && t >= 4)
                    {
                        sent = true;
                        if (!world.Campaign.TryDepart(ExpeditionDestination.ForCell(world.Campaign.Supplies[0].Path[0]), new[] { CapitalSupplyTests.Scout }, ExpeditionMode.Travel, out var reason)) throw new InvalidOperationException(reason);
                        phaseName = "차단 지점으로 원정대 이동 · 이미 출발한 보급은 유지";
                    }
                    bool blocked = world.Campaign.Supplies.Count > 0 && world.Campaign.Supplies.All(r => r.Blocked);
                    if (blocked && !restored) phaseName = "보급로 차단 · 주성의 식량·기본 무기 생산과 훈련은 지속";
                    if (!restored && blocked && t >= 9)
                    {
                        restored = true; world = HexCampaignTests.Reload(world); host.ReplaceWorld(world,host.Coordinates); host.SetSimulationSpeed(1);
                        SelectTool("world-map-open",false); phaseName = "차단 중 JSON 저장·복원 · 실물·예약·출정 명단 유지";
                    }
                    if (!withdrawn && t >= 18)
                    {
                        withdrawn = true;
                        if (!world.Campaign.TryWithdraw(out var reason)) throw new InvalidOperationException(reason);
                        phaseName = "차단 원정대 철수 · 보급 재개 후 정예·공성 훈련 재개";
                    }
                    for (int i=0;i<3;i++) if (!world.GarrisonRecruitment.TryRead(CapitalSupplyTests.Capital,out views[i],programs[i])) throw new InvalidOperationException("Missing training program.");
                    if (now >= inspect)
                    {
                        inspect = now+.25; var state = world.CaptureCheckpoint(false).campaign;
                        var fort = state.fort == CapitalSupplyTests.Capital ? state : state.otherGarrisons.Single(g=>g.fort==CapitalSupplyTests.Capital);
                        foreach (var guard in fort.guards) if (guard.awayPlan>0)
                            for(int i=0;i<3;i++) if(guard.source=="raid-"+programs[i]) departures[i].Add(guard.actor+":"+guard.awayPlan);
                    }
                    int delivered = world.Campaign.Supplies.Sum(r=>r.Delivered);
                    if (overlay.parent==null) document.rootVisualElement.Add(overlay); overlay.BringToFront();
                    overlay.text = $"주성 기본 생산과 보급 차단  |  실제 1배속 · 검증 SO 훈련 2초  |  {t:F1}초\n{phaseName}\n기본 {views[0].Personnel}명 / 출정 {departures[0].Count}회    정예 {views[1].Personnel}명 / 출정 {departures[1].Count}회    공성 {views[2].Personnel}명 / 출정 {departures[2].Count}회\n가용 무기: 기본 {views[0].Weapons} · 정예 {views[1].Weapons} · 공성 {views[2].Weapons}   보급 입고 {delivered}개   본거지 침입 {world.Defense.Entered}명";
                    if(now>=due)
                    {
                        due+=.05; if(due<now-.05) due=now+.05;
                        var previous=RenderTexture.active; RenderTexture.active=uiTarget; GL.Clear(true,true,host.WorldCamera.backgroundColor);
                        if(host.WorldCamera.enabled) RenderPipeline.SubmitRenderRequest(host.WorldCamera,new RenderPipeline.StandardRequest{destination=uiTarget});
                        RenderOffscreenPanels(); Graphics.Blit(uiTarget,scaled); RenderTexture.active=scaled;
                        pixels.ReadPixels(new Rect(0,0,1280,720),0,0); pixels.Apply(); frames.Add(pixels.GetRawTextureData<byte>().ToArray()); RenderTexture.active=previous;
                        trace.Add(FormattableString.Invariant($"{frames.Count}\t{Time.frameCount}\t{t:F6}\t{phaseName}\t{views[0].Personnel}\t{views[1].Personnel}\t{views[2].Personnel}\t{departures[0].Count}\t{departures[1].Count}\t{departures[2].Count}\t{delivered}\t{blocked}\t{world.Defense.Entered}"));
                    }
                    yield return null;
                }
                if(!restored||!withdrawn) throw new InvalidOperationException("Supply film did not complete blockade, restore and reopening.");
                host.SetSimulationSpeed(0); var folder=EvidencePath("capital-supply-film"); Directory.CreateDirectory(folder);
                for(int i=0;i<frames.Count;i++) { pixels.LoadRawTextureData(frames[i]); pixels.Apply(); File.WriteAllBytes(Path.Combine(folder,(i+1).ToString("D4")+".png"),pixels.EncodeToPNG()); }
                File.WriteAllLines(Path.Combine(folder,"frames.tsv"),trace);
                File.WriteAllText(EvidencePath("capital-supply-live-final.json"),JsonUtility.ToJson(world.CaptureCheckpoint(false),true));
            }
            finally { overlay.RemoveFromHierarchy(); UnityEngine.Object.DestroyImmediate(pixels); scaled.Release(); UnityEngine.Object.DestroyImmediate(scaled); }
        }
    }
}
