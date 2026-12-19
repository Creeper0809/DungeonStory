using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Equipment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Residents;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private const string CurrentSpeciesPending = "DungeonStory.CurrentSpeciesPending";
        private static void RequestCurrentSpeciesArtwork()
        {
            CurrentSpeciesAuthoring.Install();
            Assert.That(EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"), Is.True);
            SessionState.SetBool(CurrentSpeciesPending, true);
            EditorApplication.isPlaying = true;
        }
        [InitializeOnLoadMethod]
        private static void InstallCurrentSpeciesCapture()
        {
            EditorApplication.update -= ObserveCurrentSpeciesCapture;
            EditorApplication.update += ObserveCurrentSpeciesCapture;
        }
        private static void ObserveCurrentSpeciesCapture()
        {
            if (!Application.isPlaying || !SessionState.GetBool(CurrentSpeciesPending, false)) return;
            SessionState.SetBool(CurrentSpeciesPending, false);
            try { VerifyCurrentSpeciesArtwork(); EditorApplication.Exit(0); }
            catch (Exception exception) { Debug.LogException(exception); EditorApplication.Exit(1); }
        }
        private static void VerifyCurrentSpeciesArtwork()
        {
            var content = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
            var world = content.CreateWorld(40, 8, new CellData(TerrainKind.Ground, CellArea.Interior),
                naturalEnvironment: new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                    Array.Empty<LiquidCellVolume>(), Array.Empty<ResourceSiteDefinition>(), Array.Empty<ResourceSitePlacement>()));
            string[] kinds = { "human", "beastfolk", "slime", "demon", "goblin" };
            var rows = new List<string[]>();
            var actors = new List<string>();
            for (int sex = 0; sex < 2; sex++)
            {
                var row = new List<string>();
                foreach (string species in kinds)
                {
                    bool female = sex == 0;
                    string actor = species + (female ? "-female" : "-male");
                    int seed = 0; while ((new System.Random(seed).NextDouble() < .5) != female) seed++;
                    Assert.That(world.Construction.Workforce.TryAdd(actor, new CellCoord(2 + actors.Count * 3, 0), 12,
                        bodyPlanId: species == "slime" ? "body:slime" : "body:human",
                        origin: new CharacterOriginProfile(seed, Array.Empty<InitialProficiency>(), actor, species)), Is.True, actor);
                    Assert.That(world.Appearance.TryRead(actor, out var appearance), Is.True);
                    Assert.That(appearance.Species, Is.EqualTo(species));
                    Assert.That(appearance.Form, Does.Contain(female ? "female" : "male"));
                    if (species == "beastfolk")
                    {
                        AssertBeastfolkDyes(appearance.Dyes);
                        Assert.That(world.Appearance.TryDye(actor, CharacterDyes.Original, out var resetReason), Is.True, resetReason);
                        Assert.That(world.Appearance.TryRead(actor, out appearance), Is.True);
                    }
                    Assert.That(appearance.Dyes, Is.EqualTo(CharacterDyes.Original));
                    Assert.That(world.TryGrantStartingEquipmentForSetup(actor, new[] {
                        "equipment-item:clothing:underwear", "equipment-item:clothing:shirt",
                        "equipment-item:clothing:trousers", "equipment-item:clothing:shoes" }), Is.True, actor);
                    actors.Add(actor); row.Add(actor);
                }
                rows.Add(row.ToArray());
            }
            var catalog = Resources.Load<CharacterAppearanceCatalogSO>("EquipmentAppearanceCatalog");
            var styles = catalog.Compile();
            using var log = new StreamWriter(EvidencePath("current-species.txt")) { AutoFlush = true };
            foreach (string actor in actors)
            {
                Assert.That(world.Appearance.TryRead(actor, out var look), Is.True);
                var style = styles.RequireStyle(look.Species, look.Form);
                var original = style.Compose(Array.Empty<EquippedItemView>(), CharacterDyes.Original, 0, out _, out _);
                Assert.That(original.Count(p => p.a > 0), Is.GreaterThan(500), actor);
                if (look.Species == "slime")
                {
                    var first = style.Compose(Array.Empty<EquippedItemView>(), new CharacterDyes(-1, -1, -1, 3), 0, out _, out _);
                    var second = style.Compose(Array.Empty<EquippedItemView>(), new CharacterDyes(-1, -1, -1, 10), 0, out _, out _);
                    Assert.That(original.Where(p => p.a > 0 && p.r == p.g && p.g == p.b).Count(), Is.GreaterThan(500));
                    Assert.That(first.Where((p, i) => !p.Equals(original[i])).Count(), Is.GreaterThan(100));
                    Assert.That(second.Where((p, i) => !p.Equals(first[i])).Count(), Is.GreaterThan(100));
                }
                log.WriteLine("PASS " + actor + " " + look.Form + " equipped=" + world.EquipmentQuery.ReadLoadout(actor).Count);
            }
            for (int i = 0; i < rows.Count; i++) CaptureCurrentRow(world, rows[i], "current-" + (i == 0 ? "female" : "male") + ".png");
            foreach (string actor in actors.Where(a => a.StartsWith("slime", StringComparison.Ordinal)))
                Assert.That(world.Appearance.TryDye(actor, new CharacterDyes(-1, -1, -1, 3), out _), Is.True);
            CaptureCurrentRow(world, actors.Where(a => a.StartsWith("slime", StringComparison.Ordinal)).ToArray(), "slime-dye-3.png");
            foreach (string actor in actors.Where(a => a.StartsWith("slime", StringComparison.Ordinal)))
                Assert.That(world.Appearance.TryDye(actor, new CharacterDyes(-1, -1, -1, 10), out _), Is.True);
            CaptureCurrentRow(world, actors.Where(a => a.StartsWith("slime", StringComparison.Ordinal)).ToArray(), "slime-dye-10.png");
            var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            File.WriteAllText(EvidencePath("current-species.json"), JsonUtility.ToJson(saved));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var restored, out var reason), Is.True, reason);
            foreach (string actor in actors)
            {
                world.Appearance.TryRead(actor, out var before); restored.Appearance.TryRead(actor, out var after);
                Assert.That(after.Species, Is.EqualTo(before.Species)); Assert.That(after.Form, Is.EqualTo(before.Form));
                Assert.That(after.Dyes, Is.EqualTo(before.Dyes));
                Assert.That(restored.EquipmentQuery.ReadLoadout(actor).Select(e => e.Instance), Is.EqualTo(world.EquipmentQuery.ReadLoadout(actor).Select(e => e.Instance)));
            }
            CaptureCurrentRow(restored, rows[0], "restored-female.png");
            log.WriteLine("PASS actual composition/batch render, original gray and two body dyes, JSON retains forms/dyes/equipped identities; no actor state was edited by the art importer.");
        }
        private static void CaptureCurrentRow(GridWorld world, string[] actors, string filename)
        {
            var root = new GameObject("Current species capture"); var cameraObject = new GameObject("Current species camera");
            var target = new RenderTexture(1536, 512, 24); target.Create();
            var pixels = new Texture2D(1536, 512, TextureFormat.RGB24, false);
            var previous = RenderTexture.active;
            using var batch = new CharacterSpriteBatch(root.transform, "Current species batch", Resources.Load<CharacterAppearanceCatalogSO>("EquipmentAppearanceCatalog"));
            try
            {
                root.layer = 30; foreach (Transform child in root.transform) child.gameObject.layer = 30;
                var camera = cameraObject.AddComponent<Camera>(); camera.cullingMask = 1 << 30;
                camera.orthographic = true; camera.orthographicSize = 2; camera.aspect = 3;
                camera.backgroundColor = new Color32(40, 43, 48, 255); camera.clearFlags = CameraClearFlags.SolidColor;
                camera.transform.position = new Vector3((actors.Length - 1) * 1.1f, 1.4f, -10); camera.targetTexture = target;
                batch.Begin(world, Matrix4x4.identity);
                for (int i = 0; i < actors.Length; i++) batch.Draw(actors[i], new Vector2(i * 2.2f, .04f), Vector2.right, Vector2.up, Color.white);
                batch.End(); camera.Render(); RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, 1536, 512), 0, 0); pixels.Apply();
                File.WriteAllBytes(EvidencePath(filename), pixels.EncodeToPNG());
            }
            finally
            {
                RenderTexture.active = previous; target.Release();
                UnityEngine.Object.DestroyImmediate(cameraObject); UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(target); UnityEngine.Object.DestroyImmediate(pixels);
            }
        }
    }
}
