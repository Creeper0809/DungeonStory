using DungeonStory.World.Runtime;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Combat;
using DungeonStory.World.Environment;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Persistence;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool WeaponEffectsOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_WEAPON_FX") == "1";
        private static IEnumerable CaptureWeaponEffects()
        {
            var checks = new List<string>();
            RunWeaponPublicTests(typeof(WeaponUseMigrationTests), checks);
            Assert.That(checks.Any(row => row.StartsWith("FAIL ", StringComparison.Ordinal)), Is.False, string.Join("\n", checks));
            var world = EquipmentWorldTests.Create();
            string actor = EquipmentWorldTests.Actor;
            var gun = world.EquipmentQuery.Definitions.Where(d => d.Features.Any(f => f.Weapon is { Gunpowder: true }))
                .OrderBy(d => d.Features.Select(f => f.Weapon).First(w => w != null).ReloadSeconds).First();
            var spec = gun.Features.Select(f => f.Weapon).First(w => w != null);
            string ammo = spec.Ammunition[0].Item;
            Assert.That(world.TryGrantStartingEquipmentForSetup(actor, new[] { gun.Item }), Is.True);
            var stock = world.Facilities.Definitions.First(d => d.IsDispatchStorage && d.Seats == 0 && !d.IsConveyor);
            Assert.That(world.Facilities.TryPlaceForSetup("effects-ammunition", stock.Id, new CellCoord(10,0),0,out var why), Is.True, why);
            Assert.That(world.Facilities.TryDepositItem("effects-ammunition", ammo,12), Is.True);
            Assert.That(world.Outfitting.TryPrepare(ExpeditionContractTests.Fort, new[] {actor}, ExpeditionMode.Direct,
                new[] {new ProvisionRequest("effects-ammunition",ammo,12)}, new CellCoord(7,0),out why), Is.True, why);
            int steps=0;
            while(!world.Outfitting.View.Ready) { Assert.That(steps++,Is.LessThan(1800));world.Tick(.1,new EnvironmentStepInputs(20,70)); }
            Assert.That(world.Outfitting.TryDepart(out why),Is.True,why);
            while(world.Campaign.Phase!=ExpeditionPhase.Siege) { Assert.That(steps++,Is.LessThan(2400));world.Tick(.1,new EnvironmentStepInputs(20,70)); }
            host.ReplaceWorld(world,host.Coordinates);host.SetSimulationSpeed(0);
            var document=host.GetComponent<UIDocument>();var root=document.rootVisualElement;
            capturedPanel=document.panelSettings;previousUiTarget=capturedPanel.targetTexture;
            uiTarget=new RenderTexture(2560,1440,24,RenderTextureFormat.ARGB32);uiTarget.Create();capturedPanel.targetTexture=uiTarget;
            var camera=host.WorldCamera;var oldTarget=camera.targetTexture;camera.targetTexture=uiTarget;
            var banner=new Label("실제 사격 · 발사 섬광 / 탄환 / 잔상 / 명중 불꽃");
            banner.style.position=Position.Absolute;banner.style.left=18;banner.style.top=70;banner.style.fontSize=23;
            banner.style.color=Color.white;banner.style.backgroundColor=new Color(.03f,.07f,.10f,.94f);
            banner.style.paddingLeft=banner.style.paddingRight=12;banner.style.paddingTop=banner.style.paddingBottom=8;
            banner.style.unityFontDefinition=FontDefinition.FromFont(UnityEditor.AssetDatabase.LoadAssetAtPath<Font>("Assets/Font/Maplestory Light.ttf"));
            banner.pickingMode=PickingMode.Ignore;root.Add(banner);
            for(int i=0;i<8;i++)yield return null;
            if(root.Q<Button>("world-map-open").worldBound.width>0) { SelectTool("world-map-open",false);for(int i=0;i<6;i++)yield return null; }
            Assert.That(world.Campaign.TryDeploy(ExpeditionContractTests.Lower,new[]{actor},ExpeditionOrder.Assault,out why),Is.True,why);
            string folder=EvidencePath("projectile-frames");Directory.CreateDirectory(folder);
            var outcomes=new List<WeaponOutcome>();var report=new List<string>{"frame\trealSeconds\tshots\thits\tvisibleMeshes"};
            var captured = new List<Texture2D>();
            int frame=0,visible=0,fired=0,hits=0;double start=Time.realtimeSinceStartupAsDouble,next=start,lastShot=start;long previousSequence=0;
            while(Time.realtimeSinceStartupAsDouble-start<35 && world.Campaign.Phase==ExpeditionPhase.Siege)
            {
                double now=Time.realtimeSinceStartupAsDouble;
                if(now>=next) { world.Tick(.1,new EnvironmentStepInputs(20,70));next=now+.04; }
                world.EquipmentQuery.CollectWeaponOutcomes(0,outcomes);
                fired=outcomes.Count(o=>o.Actor==actor && o.Kind is WeaponOutcomeKind.Hit or WeaponOutcomeKind.Miss or WeaponOutcomeKind.Evaded or WeaponOutcomeKind.Covered);
                hits=outcomes.Count(o=>o.Actor==actor && o.Kind==WeaponOutcomeKind.Hit);
                long latest=outcomes.Count==0?0:outcomes[outcomes.Count-1].Sequence;
                if(latest!=previousSequence) {previousSequence=latest;lastShot=now;}
                yield return null;
                var meshes=UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None)
                    .Where(r=>r.name=="World projectile effects" && r.enabled && r.gameObject.activeInHierarchy && r.GetComponent<MeshFilter>().sharedMesh.GetIndexCount(0)>0).ToArray();
                if(meshes.Length>0)visible++;
                if(frame<64 && (meshes.Length>0 || frame==0 || now-lastShot<.24 && fired>0))
                {
                    banner.text=$"실제 사격 · {gun.Id} · 발사 {fired} / 적중 {hits}\n발사 섬광 → 탄환·잔상 → 명중 불꽃 (피해·탄약은 기존 전투 판정)";
                    captured.Add(ReadProjectileFrame(camera));frame++;
                    report.Add($"{frame}\t{now-start:0.000}\t{fired}\t{hits}\t{meshes.Length}");
                }
                if(fired>=5 && now-lastShot>.5)break;
            }
            Assert.That(fired,Is.GreaterThan(0),"The real expedition must fire a projectile weapon.");
            Assert.That(hits,Is.GreaterThan(0));Assert.That(visible,Is.GreaterThan(0),"A rendered projectile mesh must exist during actual gunfire.");
            for (int i=0;i<captured.Count;i++)
            {
                File.WriteAllBytes(Path.Combine(folder,i.ToString("D3")+".png"),captured[i].EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(captured[i]);
                yield return null;
            }
            // Stop only the simulation; transient visuals must expire without consuming ammo or causing damage.
            world.EquipmentQuery.TryReadWeapon(actor,out var before);long last=previousSequence;
            double expiry=Time.realtimeSinceStartupAsDouble+.4;
            while(Time.realtimeSinceStartupAsDouble<expiry)yield return null;
            world.EquipmentQuery.TryReadWeapon(actor,out var after);world.EquipmentQuery.CollectWeaponOutcomes(last,outcomes);
            Assert.That(after.Loaded,Is.EqualTo(before.Loaded));Assert.That(outcomes,Is.Empty);
            Assert.That(UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Any(r=>r.name=="World projectile effects" && r.enabled && r.gameObject.activeInHierarchy),Is.False);
            string json=JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(JsonUtility.FromJson<GridWorldSaveData>(json),world,out var restored,out why),Is.True,why);
            host.ReplaceWorld(restored,host.Coordinates);host.SetSimulationSpeed(0);
            for(int i=0;i<8;i++)yield return null;
            Assert.That(UnityEngine.Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Any(r=>r.name=="World projectile effects" && r.enabled && r.gameObject.activeInHierarchy),Is.False,"Restoring must not replay past projectiles.");
            banner.text="저장·복원 확인 · 지난 탄환 재생 없음 · 탄약/피해 추가 처리 없음";
            CaptureProjectileFrame(camera,EvidencePath("restored.png"));
            checks.Add($"PASS actual gunfire: {fired} shots, {hits} hits, {visible} visible effect observations, {frame} QHD frames.");
            checks.Add("PASS visual expiry does not consume ammunition or emit combat outcomes; restore skips past effects.");
            File.WriteAllLines(EvidencePath("projectile-checks.txt"),checks);File.WriteAllLines(EvidencePath("projectile-frames.tsv"),report);
            banner.RemoveFromHierarchy();camera.targetTexture=oldTarget;
        }
        private static void CaptureProjectileFrame(Camera camera,string path)
        {
            var image=ReadProjectileFrame(camera);
            try { File.WriteAllBytes(path,image.EncodeToPNG()); } finally { UnityEngine.Object.DestroyImmediate(image); }
        }
        private static Texture2D ReadProjectileFrame(Camera camera)
        {
            var previous=RenderTexture.active;var image=new Texture2D(2560,1440,TextureFormat.RGB24,false);
            try {
                RenderTexture.active=uiTarget;GL.Clear(true,true,camera.backgroundColor);
                RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest{destination=uiTarget});
                RenderOffscreenPanels();RenderTexture.active=uiTarget;image.ReadPixels(new Rect(0,0,2560,1440),0,0);image.Apply();
                return image;
            }catch { UnityEngine.Object.DestroyImmediate(image); throw; }
            finally {RenderTexture.active=previous;}
        }
    }
}
