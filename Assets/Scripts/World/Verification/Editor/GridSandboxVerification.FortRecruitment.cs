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
        private static bool FortRecruitmentOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_RECRUITMENT_PLAY") == "1";
        private static IEnumerable CaptureFortRecruitment()
        {
            var checks = new List<string>(RunContractFixture(typeof(FortRecruitmentTests)));
            File.WriteAllLines(EvidencePath("recruitment-contracts.txt"), checks);
            if (checks.Any(c => c.StartsWith("FAIL ", StringComparison.Ordinal))) throw new InvalidOperationException("Recruitment public contracts failed.");
            var world = FortRecruitmentTests.CreateWorld(trainingSeconds: 3, additionalPersonnel: 1, raid: true);
            host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(1);
            yield return null;
            SelectTool("world-map-open", false);
            var document = host.GetComponent<UIDocument>();
            capturedPanel = document.panelSettings; previousUiTarget = capturedPanel.targetTexture;
            uiTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32);
            if (!uiTarget.Create()) throw new InvalidOperationException("Cannot create recruitment capture target.");
            capturedPanel.targetTexture = uiTarget;
            var overlay = new Label { name = "recruitment-film", enableRichText = false };
            overlay.style.position = Position.Absolute; overlay.style.left = 65; overlay.style.right = 65; overlay.style.top = 80;
            var sample = document.rootVisualElement.Q<Label>("campaign-title");
            overlay.style.unityFontDefinition = sample.resolvedStyle.unityFontDefinition;
            overlay.style.unityFont = sample.resolvedStyle.unityFont;
            overlay.style.whiteSpace = WhiteSpace.Normal; overlay.style.height = 220;
            overlay.style.unityTextAlign = TextAnchor.UpperLeft;
            overlay.style.fontSize = 30; overlay.style.color = Color.white; overlay.style.backgroundColor = new Color(.025f,.06f,.08f,.96f);
            overlay.style.paddingLeft = 22; overlay.style.paddingTop = 16; overlay.style.paddingBottom = 16;
            overlay.pickingMode = PickingMode.Ignore; document.rootVisualElement.Add(overlay);
            var scaled = new RenderTexture(1280, 720, 0, RenderTextureFormat.ARGB32);
            scaled.Create(); var pixels = new Texture2D(1280,720,TextureFormat.RGB24,false);
            var frames = new List<byte[]>();
            var trace = new List<string> { "frame\tunity_frame\trealtime\tunity_unscaled_time\tspeed\tpersonnel\tfood\tweapons_available\tmanpower\tprogress\tphase\tentered\tactive" };
            double start = Time.realtimeSinceStartupAsDouble, due = start;
            bool paused = false, resumed = false, restored = false, injured = false;
            string trained = null; int away = 0; double observeAt = 0;
            string moment = "훈련 시작 · 식량과 실물 무기를 예약";
            try
            {
                while (Time.realtimeSinceStartupAsDouble - start < 25)
                {
                    double now = Time.realtimeSinceStartupAsDouble, t = now - start;
                    if (!paused && t >= .9)
                    { paused = true; if (!world.GarrisonRecruitment.TrySetPaused(HexCampaignTests.Fort, true, out var why)) throw new InvalidOperationException(why); moment = "훈련 취소 · 식량·무기 예약 반환, 병력 증가 없음"; }
                    if (!resumed && t >= 1.8)
                    { resumed = true; if (!world.GarrisonRecruitment.TrySetPaused(HexCampaignTests.Fort, false, out var why)) throw new InvalidOperationException(why); moment = "다시 훈련 · 완료될 때만 편입"; }
                    if (!restored && t >= 3)
                    { restored = true; world = HexCampaignTests.Reload(world); host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(1); SelectTool("world-map-open",false); moment = "훈련 중 JSON 저장·복원 · 같은 예약과 진행을 이어감"; }
                    if (!world.GarrisonRecruitment.TryRead(HexCampaignTests.Fort, out var view)) throw new InvalidOperationException("Missing training view.");
                    if (view.Trainee != null) trained = view.Trainee;
                    if (t >= observeAt)
                    {
                        observeAt = t + .25;
                        var saved = world.CaptureCheckpoint(false);
                        var fort = saved.campaign.otherGarrisons.Single(g => g.fort == HexCampaignTests.Fort);
                        away = fort.guards.Count(g => g.awayPlan > 0);
                    }
                    if (!injured && trained != null && Enumerable.Range(0,world.Defense.ActiveCount).Any(i=>world.Defense.ReadInvader(i).CharacterId==trained))
                    {
                        if (!world.Bodies.TryInjure(trained,"arm:left",2)) throw new InvalidOperationException("Cannot apply demonstration wound.");
                        injured = true;
                        world = HexCampaignTests.Reload(world); host.ReplaceWorld(world,host.Coordinates); host.SetSimulationSpeed(1); SelectTool("world-map-open",false);
                    }
                    if (view.Personnel == view.Target) moment = away > 0
                        ? (world.Defense.Entered > 0 ? "실제 습격과 복귀 이동 · 검증용 왼팔 부상 후 저장·복원" : "기존 Travel로 실제 병사 출정 · 출정자를 빈자리로 세지 않음")
                        : world.Defense.Entered > 0 ? "같은 병사 귀환 완료 · 부상과 지급받은 실물 무기 유지" : "훈련 완료 · 같은 실물 무기를 지급하고 수비대 편입";
                    string health = trained != null && world.Bodies.TryReadPart(trained,"arm:left",out var arm) ? $"왼팔 {arm.Health:F1}" : "신체 생성 전";
                    if (overlay.parent == null) document.rootVisualElement.Add(overlay);
                    overlay.BringToFront();
                    overlay.text = $"인간 거점 충원·보급  |  1배속 실제 진행  |  검증 SO: 훈련 3초  |  {t:F2}초\n{moment}\n주둔/출정 포함 {view.Personnel}/{view.Target}명   식량 {view.Food}   가용 무기 {view.Weapons}   징집 여력 {view.Manpower}   출정 중 {away}명   {health}\n훈련 {view.Elapsed:F1}/{view.Duration:F1}초   중지 {view.Paused}   침입 {world.Defense.Entered}명 / 현장 {world.Defense.ActiveCount}명";
                    if (now >= due)
                    {
                        due += .05; if (due < now - .05) due = now + .05;
                        var previous = RenderTexture.active;
                        RenderTexture.active = uiTarget; GL.Clear(true,true,host.WorldCamera.backgroundColor);
                        if (host.WorldCamera.enabled) RenderPipeline.SubmitRenderRequest(host.WorldCamera,new RenderPipeline.StandardRequest { destination = uiTarget });
                        RenderOffscreenPanels(); Graphics.Blit(uiTarget,scaled); RenderTexture.active = scaled;
                        pixels.ReadPixels(new Rect(0,0,1280,720),0,0); pixels.Apply();
                        frames.Add(pixels.GetRawTextureData<byte>().ToArray()); RenderTexture.active = previous;
                        trace.Add(FormattableString.Invariant($"{frames.Count}\t{Time.frameCount}\t{now-start:F6}\t{Time.unscaledTimeAsDouble:F6}\t1\t{view.Personnel}\t{view.Food}\t{view.Weapons}\t{view.Manpower}\t{view.Elapsed:F6}\t{moment}\t{world.Defense.Entered}\t{world.Defense.ActiveCount}"));
                    }
                    yield return null;
                }
                host.SetSimulationSpeed(0);
                var folder = EvidencePath("recruitment-film"); Directory.CreateDirectory(folder);
                File.WriteAllText(Path.Combine(folder,"overlay-layout.txt"), $"text={overlay.text}\nfont={overlay.resolvedStyle.unityFontDefinition}\nfontSize={overlay.resolvedStyle.fontSize}\nbounds={overlay.worldBound}\npanel={overlay.panel!=null}");
                for (int i=0;i<frames.Count;i++)
                {
                    pixels.LoadRawTextureData(frames[i]); pixels.Apply();
                    File.WriteAllBytes(Path.Combine(folder,(i+1).ToString("D4")+".png"),pixels.EncodeToPNG());
                }
                File.WriteAllLines(Path.Combine(folder,"frames.tsv"),trace);
                File.WriteAllText(EvidencePath("recruitment-live-final.json"),JsonUtility.ToJson(world.CaptureCheckpoint(false),true));
            }
            finally
            {
                overlay.RemoveFromHierarchy(); UnityEngine.Object.DestroyImmediate(pixels); scaled.Release(); UnityEngine.Object.DestroyImmediate(scaled);
            }
        }
    }
}
