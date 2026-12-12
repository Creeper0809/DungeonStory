using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Persistence;
using NUnit.Framework;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static IEnumerator CaptureTorchVfx()
        {
            var save=JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText("Artifacts/QA/Runs/2026-12/TravelFacing/after-02/torch-final.json"));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,host.World,out var world,out var reason),Is.True,reason);
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            yield return null;yield return null;
            var torch=world.Facilities.Snapshots.First(n=>n.Definition.Id=="cave-torch");
            host.WorldCamera.orthographicSize=1.8f;
            host.WorldCamera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(torch.Cell.X+.5f,torch.Cell.Y+1.1f,-10));
            var target=new RenderTexture(1280,720,24);target.Create();
            var pixels=new Texture2D(1280,720,TextureFormat.RGB24,false);
            var folder=EvidencePath("torch-vfx-frames");Directory.CreateDirectory(folder);
            var glow=host.GetComponentsInChildren<MeshRenderer>().Single(m=>m.name=="Facility flame glow");
            Assert.That(glow.sharedMaterial.shader.name,Is.EqualTo("DungeonStory/World/FlameGlow"));
            Assert.That(glow.sharedMaterial.renderQueue,Is.GreaterThanOrEqualTo(3000));
            Color32[] Capture(string path)
            {
                var previous=RenderTexture.active;
                try
                {
                    UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(host.WorldCamera,
                        new UnityEngine.Rendering.RenderPipeline.StandardRequest{destination=target});
                    RenderTexture.active=target;pixels.ReadPixels(new Rect(0,0,1280,720),0,0);pixels.Apply();
                    File.WriteAllBytes(EvidencePath(path),pixels.EncodeToPNG());return pixels.GetPixels32();
                }
                finally{RenderTexture.active=previous;}
            }
            glow.enabled=false;var without=Capture("tree-without-glow.png");
            glow.enabled=true;var with=Capture("tree-with-glow.png");
            int darkened=0,brightened=0;
            for(int i=0;i<with.Length;i++)
            {
                if(with[i].r+2<without[i].r || with[i].g+2<without[i].g || with[i].b+2<without[i].b)darkened++;
                if(with[i].r>without[i].r+2 || with[i].g>without[i].g+2 || with[i].b>without[i].b+2)brightened++;
            }
            Assert.That(darkened,Is.Zero,"Halo must never cut out/darken the tree behind it.");
            Assert.That(brightened,Is.GreaterThan(0),"Halo must actually contribute.");
            save=JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText("Artifacts/QA/Runs/2026-12/CaveTorch/play-05/torch-final.json"));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save,host.World,out world,out reason),Is.True,reason);
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            yield return null;yield return null;
            torch=world.Facilities.Snapshots.Single(n=>n.Id=="qa-route-torch-1");
            host.WorldCamera.orthographicSize=2.4f;
            host.WorldCamera.transform.position=host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(torch.Cell.X+.5f,torch.Cell.Y+1.1f,-10));
            var atlas=host.GetComponentsInChildren<MeshFilter>().Single(m=>m.name=="Facility fire atlas").sharedMesh;
            var uv=atlas.uv;int changes=0,maxEmbers=0,maxSmoke=0,frame=0;
            float minLight=float.MaxValue,maxLight=float.MinValue;
            var pools=host.GetComponentsInChildren<ParticleSystem>();
            host.SetSimulationSpeed(1);double began=Time.realtimeSinceStartupAsDouble,next=began;
            try
            {
                while(Time.realtimeSinceStartupAsDouble-began<6)
                {
                    yield return null;
                    if(Time.realtimeSinceStartupAsDouble<next)continue;
                    var current=atlas.uv;if(!uv.SequenceEqual(current)){changes++;uv=current;}
                    foreach(var ps in pools)
                    {
                        if(ps.name=="Fire embers")maxEmbers=Mathf.Max(maxEmbers,ps.particleCount);
                        if(ps.name=="Fire smoke")maxSmoke=Mathf.Max(maxSmoke,ps.particleCount);
                    }
                    var previous=RenderTexture.active;
                    try
                    {
                        UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(host.WorldCamera,
                            new UnityEngine.Rendering.RenderPipeline.StandardRequest{destination=target});
                        RenderTexture.active=target;pixels.ReadPixels(new Rect(0,0,1280,720),0,0);pixels.Apply();
                        File.WriteAllBytes(Path.Combine(folder,$"{frame:D5}.png"),pixels.EncodeToPNG());
                    }
                    finally{RenderTexture.active=previous;}
                    Assert.That(Shader.GetGlobalFloat("_DungeonFlameEnabled"),Is.EqualTo(1));
                    var field=(Texture2D)Shader.GetGlobalTexture("_DungeonFlameField");
                    Vector4 coefficient=field.GetPixel(torch.Cell.X,torch.Cell.Y);
                    float wave=Vector4.Dot(coefficient,Shader.GetGlobalVector("_DungeonFlameRhythm"));
                    minLight=Mathf.Min(minLight,wave);maxLight=Mathf.Max(maxLight,wave);
                    frame++;next=began+frame*.05;
                }
                Assert.That(maxLight-minLight,Is.GreaterThan(.025f),"Surrounding light must flicker.");
                Assert.That(changes,Is.GreaterThan(20),"Actual facility flame atlas must animate.");
                Assert.That(maxEmbers,Is.GreaterThan(0));Assert.That(maxSmoke,Is.GreaterThan(0));
                host.SetSimulationSpeed(0);yield return null;yield return null;
                Capture("torch-pause-a.png");var pausedRhythm=Shader.GetGlobalVector("_DungeonFlameRhythm");
                var pausedUv=atlas.uv;var pausedColors=atlas.colors32;double pausedTime=world.Facilities.SimulatedSeconds;
                for(int i=0;i<15;i++)yield return null;
                Assert.That(world.Facilities.SimulatedSeconds,Is.EqualTo(pausedTime));
                Assert.That(atlas.uv,Is.EqualTo(pausedUv));Assert.That(atlas.colors32,Is.EqualTo(pausedColors));
                Capture("torch-vfx.png");
                Assert.That(Shader.GetGlobalVector("_DungeonFlameRhythm"),Is.EqualTo(pausedRhythm));
                File.WriteAllText(EvidencePath("torch-vfx-result.txt"),$"PASS tree halo: darkened={darkened}, brightened={brightened}; underground light modulation {minLight:F4}..{maxLight:F4}; restored real Demo torch: frame changes {changes}, max embers {maxEmbers}, smoke {maxSmoke}; pause retains UV/color/time. Captured {frame} frames at 1x.\n");
            }
            finally
            {
                host.SetSimulationSpeed(0);Object.DestroyImmediate(pixels);target.Release();Object.DestroyImmediate(target);
            }
        }
    }
}
