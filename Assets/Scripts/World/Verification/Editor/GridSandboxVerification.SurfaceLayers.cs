using System;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;
namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static void CaptureSurfaceLayers(Camera camera,Action<string> capture,int frame)
        {
            var all=host.GetComponentsInChildren<Renderer>(true);
            var shadows=all.Where(r=>r.name=="Character contact shadows").ToArray();
            var decals=all.Where(r=>r.name=="Surface contact traces").ToArray();
            capture(EvidencePath($"layers-{frame}-normal.png"));
            CaptureGlobal("unshifted-light",()=>Shader.SetGlobalFloat("_DungeonActorLightLift",0));
            var doorMaterials=all.Select(r=>r.sharedMaterial).Where(m=>m && m.HasProperty("_LightCellOffsetY") && m.GetFloat("_LightCellOffsetY")>0).Distinct().ToArray();
            var doorOffsets=doorMaterials.Select(m=>m.GetFloat("_LightCellOffsetY")).ToArray();
            try{foreach(var m in doorMaterials)m.SetFloat("_LightCellOffsetY",0);capture(EvidencePath($"layers-{frame}-unshifted-door.png"));}
            finally{for(int i=0;i<doorMaterials.Length;i++)doorMaterials[i].SetFloat("_LightCellOffsetY",doorOffsets[i]);}
            Toggle(shadows,"no-contact");Toggle(decals,"no-decals");
            CaptureGlobal("no-wet",()=>Shader.SetGlobalFloat("_DungeonSurfaceDetailsEnabled",0));
            CaptureGlobal("no-sky",()=>{var v=Shader.GetGlobalVector("_DungeonSkyDirection");v.w=0;Shader.SetGlobalVector("_DungeonSkyDirection",v);});
            File.WriteAllLines(EvidencePath($"layers-{frame}.txt"),all.Where(r=>r.enabled).Select(r=>$"{r.name}: shader={r.sharedMaterial?.shader?.name} order={r.sortingOrder} z={r.transform.position.z}"));
            void Toggle(Renderer[] group,string label)
            {
                var states=group.Select(r=>r.enabled).ToArray();
                try{foreach(var r in group)r.enabled=false;capture(EvidencePath($"layers-{frame}-{label}.png"));}
                finally{for(int i=0;i<group.Length;i++)group[i].enabled=states[i];}
            }
            void CaptureGlobal(string label,Action apply)
            {
                var oldLift=Shader.GetGlobalFloat("_DungeonActorLightLift");
                var oldSky=Shader.GetGlobalVector("_DungeonSkyDirection");var oldWet=Shader.GetGlobalFloat("_DungeonSurfaceDetailsEnabled");
                void Begin(ScriptableRenderContext context,Camera active){if(active==camera)apply();}
                RenderPipelineManager.beginCameraRendering+=Begin;
                try{capture(EvidencePath($"layers-{frame}-{label}.png"));}
                finally{RenderPipelineManager.beginCameraRendering-=Begin;Shader.SetGlobalFloat("_DungeonActorLightLift",oldLift);Shader.SetGlobalVector("_DungeonSkyDirection",oldSky);Shader.SetGlobalFloat("_DungeonSurfaceDetailsEnabled",oldWet);}
            }
        }
    }
}
