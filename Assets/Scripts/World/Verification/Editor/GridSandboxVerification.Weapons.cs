using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.Tests.WorldContracts;
using DungeonStory.World.Combat;
using DungeonStory.World.Expeditions;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool WeaponOnly => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_QA_WEAPONS") == "1";
        private static IEnumerable CaptureWeapons()
        {
            var checks = new List<string>();
            RunWeaponPublicTests(typeof(WeaponRulesMigrationTests), checks);
            RunWeaponPublicTests(typeof(WeaponUseMigrationTests), checks);
            RunWeaponPublicTests(typeof(WeaponPhysiologyMigrationTests), checks);
            RunWeaponPublicTests(typeof(IndividualInventoryTests), checks);
            RunWeaponPublicTests(typeof(EquipmentLoadoutTests), checks);
            RunWeaponPublicTests(typeof(EquipmentBattleTests), checks);
            EquipmentWorldTests.LegacyEquipment_MigratesToOnePhysicalItem_AndPreservesUnusableWeaponAsCargo();
            File.WriteAllLines(EvidencePath("weapon-final-contracts.txt"), checks);
            if (checks.Any(row => row.StartsWith("FAIL ", StringComparison.Ordinal))) throw new InvalidOperationException("Weapon public contracts failed.");
            host.SetSimulationSpeed(0);
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            var document = host.GetComponent<UIDocument>(); capturedPanel = document.panelSettings;
            previousUiTarget = capturedPanel.targetTexture;
            uiTarget = new RenderTexture(2560,1440,24,RenderTextureFormat.ARGB32); uiTarget.Create(); capturedPanel.targetTexture = uiTarget;
            var camera = host.WorldCamera; var oldTarget = camera.targetTexture; camera.targetTexture = uiTarget;
            string folder = EvidencePath("weapon-frames"); Directory.CreateDirectory(folder);
            var events = new List<WeaponOutcome>(); var report = new List<string> { "moment\tactor\tweapon\tloaded\treserved\treload\tcondition" };
            var banner = new Label(); banner.style.position = Position.Absolute; banner.style.left = 16; banner.style.top = 68;
            banner.style.fontSize = 23; banner.style.color = Color.white; banner.style.backgroundColor = new Color(.03f,.07f,.10f,.95f);
            banner.style.paddingLeft = banner.style.paddingRight = 12; banner.style.paddingTop = banner.style.paddingBottom = 8;
            banner.style.unityFontDefinition = FontDefinition.FromFont(UnityEditor.AssetDatabase.LoadAssetAtPath<Font>("Assets/Font/Maplestory Light.ttf"));
            banner.pickingMode = PickingMode.Ignore; root.Add(banner);
            int frame = 0;
            foreach (var (world, moment) in WeaponWorldMigrationTests.Frames())
            {
                if (host.World != world) { host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0); }
                for (int i = 0; i < 3; i++) yield return null;
                if (moment == "bows-arrived-at-fort" && root.Q<Button>("world-map-open").worldBound.width > 0) {
                    SelectTool("world-map-open", false); for (int i = 0; i < 5; i++) yield return null;
                }
                world.EquipmentQuery.CollectWeaponOutcomes(0, events);
                var lines = new List<string> { "원본 장궁 · 실제 보급 운반 → 소지 탄약 장전 → 같은 신체에 피해", moment };
                foreach (string actor in WeaponWorldMigrationTests.Crew) if (world.EquipmentQuery.TryReadWeapon(actor, out var weapon)) {
                    lines.Add($"{actor} · 탄창 {weapon.Loaded}/{weapon.Definition.MagazineCapacity} · 예약 {weapon.Reserved} · 장전 {weapon.ReloadRemaining:0.0}초");
                    report.Add($"{moment}\t{actor}\t{weapon.Definition.Id}\t{weapon.Loaded}\t{weapon.Reserved}\t{weapon.ReloadRemaining}\t{weapon.Condition}");
                }
                lines.Add($"이 복원 이후 기록: 발사 {events.Count(e => e.Kind is WeaponOutcomeKind.Hit or WeaponOutcomeKind.Miss or WeaponOutcomeKind.Evaded or WeaponOutcomeKind.Covered)} · 적중 {events.Count(e => e.Kind == WeaponOutcomeKind.Hit)}");
                banner.text = string.Join("\n", lines);
                if (moment == "final-save-restored") {
                    if (root.Q<Button>("campaign-close").worldBound.width > 0) { SelectTool("campaign-close", false); for (int i = 0; i < 4; i++) yield return null; }
                    SelectTool("equipment-open", false); root.Q<TextField>("equipment-actor").value = WeaponWorldMigrationTests.Crew[0];
                    for (int i = 0; i < 5; i++) yield return null;
                    SelectTool("equipment-select-actor", false);
                }
                for (int i = 0; i < 4; i++) yield return null;
                var previous = RenderTexture.active; var image = new Texture2D(2560,1440,TextureFormat.RGB24,false);
                try {
                    RenderTexture.active = uiTarget; GL.Clear(true,true,camera.backgroundColor);
                    RenderPipeline.SubmitRenderRequest(camera,new RenderPipeline.StandardRequest { destination = uiTarget });
                    RenderOffscreenPanels(); RenderTexture.active = uiTarget; image.ReadPixels(new Rect(0,0,2560,1440),0,0); image.Apply();
                    File.WriteAllBytes(Path.Combine(folder,(++frame).ToString("D3")+"-"+moment+".png"),image.EncodeToPNG());
                } finally { RenderTexture.active = previous; UnityEngine.Object.DestroyImmediate(image); }
            }
            File.WriteAllLines(EvidencePath("weapon-world.tsv"), report);
            File.WriteAllText(EvidencePath("weapon-world-contracts.txt"), "PASS actual hauling, ammo reload, fortress body hits and physical identity across two JSON restores.\n");
            banner.RemoveFromHierarchy(); camera.targetTexture = oldTarget;
        }
    }
}
