using System.Collections;
using System.Collections.Generic;
using System.IO;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static void VerifyCampaignContracts()
        {
            RequireBatch();
            var results=new List<string>();
            foreach(var type in new[]{typeof(CampaignProgressTests),typeof(CampaignPacingTests),typeof(CampaignWorldTests),typeof(RaidPlanContractTests),
                typeof(WorldTravelMissionTests),typeof(FortGuardPostContractTests),typeof(GuardDisplacementTests)})
                results.AddRange(RunContractFixture(type));
            File.WriteAllLines(EvidencePath("campaign-regression-contracts.txt"),results);
            if(results.Exists(r=>r.StartsWith("FAIL ",System.StringComparison.Ordinal)))
                throw new System.InvalidOperationException("Campaign/travel/guard regression failed; inspect campaign-regression-contracts.txt.");
        }
        private static bool CampaignProgressOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_CAMPAIGN_PLAY")=="1";
        private static IEnumerable CaptureCampaignProgress()
        {
            host.SetSimulationSpeed(0);
            capturedPanel=host.GetComponent<UIDocument>().panelSettings;
            previousUiTarget=capturedPanel.targetTexture;
            uiTarget=new RenderTexture(2560,1440,24,RenderTextureFormat.ARGB32);
            Assert.That(uiTarget.Create(),Is.True);capturedPanel.targetTexture=uiTarget;
            var output=EvidencePath("campaign-frames");Directory.CreateDirectory(output);
            var rows=new List<string>{"frame\tmoment\tphase\tcontrol\tentered\tactive\tvictory"};
            GridWorld prior=null;int frame=0;
            foreach(var state in CampaignWorldTests.CaptureFrames(()=>SelectTool("campaign-victory-ack",false)))
            {
                if(!ReferenceEquals(prior,state.world))
                {
                    host.ReplaceWorld(state.world,host.Coordinates);host.SetSimulationSpeed(0);prior=state.world;
                    yield return null;
                    SelectTool("world-map-open",false);
                }
                for(int i=0;i<3;i++)yield return null;
                var progress=state.world.CampaignProgress.ReadProgress();
                if(progress.Completed&&!progress.CompletionAcknowledged)
                {
                    var root=host.GetComponent<UIDocument>().rootVisualElement;
                    var banner=root.Q("campaign-victory");
                    Assert.That(banner.resolvedStyle.display,Is.EqualTo(DisplayStyle.Flex));
                    Assert.That(banner.parent.IndexOf(banner),Is.EqualTo(banner.parent.childCount-1),"Victory must draw above the full-screen map.");
                    Assert.That(banner.worldBound.width,Is.GreaterThan(400));
                    Assert.That(banner.worldBound.height,Is.GreaterThan(100));
                    var viewport=root.Q("campaign-layer").worldBound;
                    Assert.That(banner.worldBound.xMin,Is.GreaterThanOrEqualTo(viewport.xMin));
                    Assert.That(banner.worldBound.xMax,Is.LessThanOrEqualTo(viewport.xMax));
                    Assert.That(banner.worldBound.yMin,Is.GreaterThanOrEqualTo(viewport.yMin));
                    Assert.That(banner.worldBound.yMax,Is.LessThanOrEqualTo(viewport.yMax));
                    File.AppendAllText(Path.Combine(output,"victory-layout.txt"),$"{state.moment}: document={root.worldBound}; parent={banner.parent.worldBound}; viewport={viewport}; banner={banner.worldBound}; visibility={banner.resolvedStyle.visibility}; opacity={banner.resolvedStyle.opacity}\n");
                }
                var camera=host.WorldCamera;
                if(state.world.Campaign.Phase==ExpeditionPhase.Siege)
                    RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=uiTarget});
                RenderOffscreenPanels();
                var previous=RenderTexture.active;var image=new Texture2D(2560,1440,TextureFormat.RGB24,false);
                try
                {
                    RenderTexture.active=uiTarget;image.ReadPixels(new Rect(0,0,2560,1440),0,0);image.Apply();
                    File.WriteAllBytes(Path.Combine(output,(++frame).ToString("D3")+"-"+state.moment+".png"),image.EncodeToPNG());
                }
                finally {RenderTexture.active=previous;Object.DestroyImmediate(image);}
                var world=state.world;rows.Add($"{frame}\t{state.moment}\t{world.Campaign.Phase}\t{world.Campaign.ObjectiveProgress}\t{world.Defense.Entered}\t{world.Defense.ActiveCount}\t{world.CampaignProgress.ReadProgress().Completed}");
            }
            File.WriteAllLines(Path.Combine(output,"frames.tsv"),rows);
        }
    }
}
