using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using CharacterDyes = DungeonStory.World.Residents.CharacterDyes;
using DungeonStory.World.Persistence;
using DungeonStory.World.Research;
using DungeonStory.World.Presentation;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private const string DemoRunProofKey = "DungeonStory.DemoRunProof";
        private static IEnumerator demoRunProof;
        private static string demoRunError;

        public static void RequestLocalMapPlay()
        {
            RequireBatch();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_INSTALL_DURABILITY") == "1")
                DemoDurabilityAuthoring.Install();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_INSTALL_FRAMES") == "1")
                DemoDurabilityAuthoring.InstallFrames();
            BeginDemoRunPlay(false, localMap:true);
        }
        private static bool LocalMapProof => SessionState.GetBool(DemoRunProofKey + ".localMap", false);
        private static bool OrderPreviewProof => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_ORDER_PREVIEW_CAPTURE") == "1";
        private static bool SpeciesProof => SessionState.GetBool(DemoRunProofKey + ".species", false);
        public static void RequestDemoRunPlay()
        {
            RequireBatch();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_RESEARCH_LABELS") == "install")
                DungeonCoreResearchAuthoring.RepairWarehouseLabel();
            if (System.Environment.GetEnvironmentVariable("DUNGEONSTORY_STOCK_HUD") == "install")
                StockDisplayNameAuthoring.Apply();
            string mode = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_AUDIT_BEASTFOLK");
            if (mode == "install")
            {
                DungeonStoneStartAuthoring.UseDefaultResidents();
                BeastfolkDyeAuthoring.Rebuild();
            }
            if (mode is "install" or "play")
            {
                DungeonStory.Tests.WorldContracts.NewGameDraftContractTests.Verify();
                DungeonStory.Tests.WorldContracts.CharacterAppearanceContractTests.Verify();
            }
            BeginDemoRunPlay(false, species: mode is "install" or "play");
        }
        public static void RequestAutonomousRaidPlay() => BeginDemoRunPlay(true);
        private static bool RaidProof => SessionState.GetBool(DemoRunProofKey + ".raids", false);
        public static void RequestStartingTerrainPlay() => BeginDemoRunPlay(false, true);
        private static bool TerrainProof => SessionState.GetBool(DemoRunProofKey + ".terrain", false);
        public static void RequestFieldWorkPlay() => BeginDemoRunPlay(false, field: true);
        private static bool FieldProof => SessionState.GetBool(DemoRunProofKey + ".field", false);
        private static void BeginDemoRunPlay(bool raids, bool terrain = false, bool field = false, bool surface = false, bool localMap = false, bool species = false)
        {
            RequireBatch();
            SessionState.SetBool(DemoRunProofKey + ".species", species);
            SessionState.SetBool(DemoRunProofKey + ".field", field);
            SessionState.SetBool(DemoRunProofKey + ".surface", surface);
            SessionState.SetBool(DemoRunProofKey + ".localMap", localMap);
            SessionState.SetBool(DemoRunProofKey + ".raids", raids);
            SessionState.SetBool(DemoRunProofKey + ".terrain", terrain);
            SessionState.SetBool(ActiveKey, false);
            SessionState.SetBool(DemoProofKey, false);
            SessionState.SetBool(DemoRunProofKey, true);
            SessionState.SetFloat(DemoRunProofKey + ".start", (float)EditorApplication.timeSinceStartup);
            EditorSceneManager.OpenScene("Assets/Scenes/DemoTitle.unity");
            // Finish pending Editor initialization (including Search) before entering the actual test scene.
            EditorApplication.delayCall += () => EditorApplication.isPlaying = true;
        }

        [InitializeOnLoadMethod]
        private static void InstallDemoRunProof()
        { EditorApplication.update -= ObserveDemoRunProof; EditorApplication.update += ObserveDemoRunProof; }

        private static void ObserveDemoRunProof()
        {
            if (!SessionState.GetBool(DemoRunProofKey, false)) return;
            try
            {
                if (EditorApplication.timeSinceStartup - SessionState.GetFloat(DemoRunProofKey + ".start", 0) > 180)
                    throw new TimeoutException("Demo run menu verification timed out.");
                if (!EditorApplication.isPlaying) return;
                if (demoRunProof == null) { Application.logMessageReceived += DemoRunLog; demoRunProof = SurfaceProof || LocalMapProof ? CaptureSurfaceLife() : CaptureDemoRun(); }
                if (demoRunError != null) throw new InvalidOperationException(demoRunError);
                if (demoRunProof.MoveNext()) return;
                if (StockProof) { EndDemoRunProof(true, "PASS stock summary, many-item catalog, filters, pin and fold persistence."); return; }
                if (SpeciesProof) { EndDemoRunProof(true, "PASS starting party, reroll, saved equipment, previous slime checkpoint and human invaders."); return; }
                if (LocalMapProof)
                {
                    EndDemoRunProof(true, FrameProof ? "PASS building frame choices, construction, repairs and persistence."
                        : OrderPreviewProof ? "PASS resource inspectors, hover, drag, filters and cancellation."
                        : "PASS settlement map navigation, visibility and combat alerts.");
                    return;
                }
                if (SurfaceProof)
                {
                    EndDemoRunProof(true, System.Environment.GetEnvironmentVariable("DUNGEONSTORY_HUNT_CAPTURE") == "1"
                        ? "PASS hunting, gear, natural encounters, cancellation and reload."
                        : "PASS surface life, three new games, harvest and persisted growth.");
                    return;
                }
                if (FieldProof) { EndDemoRunProof(true, "PASS new game stock, real ladder and rope deployment and two-way access in controlled cliff worlds."); return; }
                if (TerrainProof) { EndDemoRunProof(true, "PASS all six actual new-game cave/lake layouts, half-cell shallow and at-least-one-cell deep lake-first cases, non-swimming shallow passage and deep blocking, first deep lake bridge on a separate copy, first water and entrance within twenty cells, dry collection banks, local shelf/placement access, resource inspection and initial discoveries. Fixed cave length, exit and lighting constraints excluded."); return; }
                if (RaidProof) { EndDemoRunProof(true, "PASS autonomous scout and attack HUD from simulated demo checkpoints, no user slot."); return; }
                EndDemoRunProof(true, "PASS actual new-game UI, menu save, restart cancellation and first-day restoration, overwrite cancellation and backup, title/continue, game load, controlled zero-core-health save restoration and result restart, damaged original preservation. No user save slot was opened or written. Controlled plate assembly, facility upgrade tile, research exclusion, upgrade confirmation/cancellation, delivery, victory, animated defeat and stopped time verified. Natural resource acquisition and balance excluded.");
            }
            catch (Exception exception) { EndDemoRunProof(false, exception.ToString()); }
        }

        private static void DemoRunLog(string condition, string stack, LogType type)
        { if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert) demoRunError = condition + "\n" + stack; }

        private static void EndDemoRunProof(bool passed, string detail)
        {
            SessionState.SetBool(DemoRunProofKey, false);
            Application.logMessageReceived -= DemoRunLog;
            try { (demoRunProof as IDisposable)?.Dispose(); }
            finally { demoRunProof = null; ReleaseDemoCapture(); }
            File.WriteAllText(EvidencePath(LocalMapProof ? "map-play.txt" : SurfaceProof ? "surface-play.txt" : TerrainProof ? "terrain-play.txt" : RaidProof ? "autonomous-raid-play.txt" : "demo-run-play.txt"), (passed ? "PASS\n" : "FAIL\n") + detail);
            Finish(passed, detail);
        }

        // The scenario is restored in memory; no SaveAssets or user-slot backup/restore is permitted here.
        private sealed class DemoVerificationSaveScope : IDisposable
        {
            internal readonly DemoScenarioSO Scenario;
            internal readonly DemoSaveFile Files;
            private readonly string originalDirectory;
            private readonly bool wasDirty;

            internal DemoVerificationSaveScope()
            {
                Assert.That(Application.isEditor && EditorApplication.isPlaying, Is.True);
                Scenario = AssetDatabase.LoadAssetAtPath<DemoScenarioSO>("Assets/Settings/World/Demo/DemoScenario.asset");
                Assert.That(Scenario, Is.Not.Null);
                var serialized = new SerializedObject(Scenario);
                originalDirectory = serialized.FindProperty("saveDirectory").stringValue;
                string fileName = serialized.FindProperty("saveFileName").stringValue;
                string isolatedDirectory = "DemoQA/" + Guid.NewGuid().ToString("N");
                string folder = Path.GetFullPath(Path.Combine(Application.persistentDataPath, isolatedDirectory));
                Assert.That(Directory.Exists(folder), Is.False, "QA save folder must be create-only.");
                Files = new DemoSaveFile(Path.Combine(folder, fileName));
                wasDirty = EditorUtility.IsDirty(Scenario);
                serialized.FindProperty("saveDirectory").stringValue = isolatedDirectory;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                File.WriteAllText(EvidencePath("demo-qa-save-scope.txt"), "QA-only scenario override; not saved to Assets.\noriginal=" + Files.Original + "\ncurrent=" + Files.Current + "\nbackup=" + Files.Backup + "\n");
            }

            public void Dispose()
            {
                if (!Scenario) return;
                var serialized = new SerializedObject(Scenario);
                serialized.FindProperty("saveDirectory").stringValue = originalDirectory;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                if (!wasDirty) EditorUtility.ClearDirty(Scenario);
            }
        }

        private static void SelectStudy(VisualElement root, string id)
        {
            var tile = root.Q<Button>("study-" + id);
            Assert.That(tile, Is.Not.Null, id);
            Assert.That(tile.style.display.value, Is.Not.EqualTo(DisplayStyle.None), id);
            DemoRunClick(root, tile.name);
            Assert.That(tile.ClassListContains("current"), Is.True, id);
        }

        private static void CheckStudyCatalog(VisualElement root)
        {
            var research = host.World.Research;
            var tree = root.Q("research-tree");
            var tiles = tree.Query<Button>(className: "study-node").ToList();
            CollectionAssert.AreEquivalent(research.Projects.Where(p => !research.IsUpgrade(p.Id)).Select(p => p.Id),
                tiles.Select(t => (string)t.userData));
            var visible = tiles.Where(t => t.resolvedStyle.display != DisplayStyle.None).ToList();
            Assert.That(visible, Is.Not.Empty);
            foreach (var tile in visible)
            {
                Assert.That(tile.worldBound.width, Is.Positive);
                Assert.That(visible.Any(other => tile != other && tile.worldBound.Overlaps(other.worldBound)), Is.False, tile.name);
            }
            Assert.That(root.Q("research-settings").worldBound.yMin, Is.GreaterThanOrEqualTo(0));
            Assert.That(root.Q("research-settings").worldBound.yMax, Is.LessThanOrEqualTo(root.Q("research-open").worldBound.yMin + 1));
        }

        private static IEnumerable CheckResearchHint(VisualElement root)
        {
            var tab = root.Q<Button>("research-open");
            var caption = tab.Q<Label>("first-research-hint");
            Assert.That(caption, Is.Not.Null);
            Assert.That(caption.text, Is.EqualTo("연구"));
            Assert.That(caption.pickingMode, Is.EqualTo(PickingMode.Ignore));
            Assert.That(root.Q<Label>("status").text, Is.Null.Or.Empty);
            var bounds = tab.worldBound;
            var oldCapture = Time.captureDeltaTime;
            bool record = System.Environment.GetEnvironmentVariable("DUNGEONSTORY_CAPTURE_RESEARCH_HINT") == "1";
            try
            {
                Time.captureFramerate = 25;
                int previous = Time.frameCount;
                float minY = float.PositiveInfinity, maxY = float.NegativeInfinity;
                for (int frame = 0; frame < 75; frame++)
                {
                    do { yield return null; } while (Time.frameCount == previous);
                    previous = Time.frameCount;
                    Assert.That(tab.worldBound, Is.EqualTo(bounds), "The clickable area must stay still.");
                    Assert.That(host.SimulationSpeed, Is.Zero);
                    float y = caption.worldBound.center.y;
                    minY = Mathf.Min(minY, y);
                    maxY = Mathf.Max(maxY, y);
                    if (record) SaveDemoGame($"research-hint-{frame:000}.png");
                }
                Assert.That(maxY - minY, Is.GreaterThan(3f));
                File.WriteAllText(EvidencePath("research-hint.txt"), $"Paused at 25 fps, 75 frames. Fixed button {bounds}, caption Y {minY:F2}..{maxY:F2}.");
            }
            finally { Time.captureDeltaTime = oldCapture; }
        }

        private static IEnumerable CheckStudyOrders(VisualElement root)
        {
            const string fire = "research:core-hearth", trade = "research:core-trade", defense = "research:core-defense";
            var research = host.World.Research;
            DemoRunClick(root, "research-open");
            foreach (var frame in DemoRunFrames(6)) yield return frame;
            foreach (string id in new[] { fire, trade, defense })
            {
                SelectStudy(root, id);
                DemoRunClick(root, "research-add");
                Assert.That(root.Q<Button>("research-add").enabledSelf, Is.False);
                foreach (var frame in DemoRunFrames(2)) yield return frame;
            }
            CollectionAssert.AreEqual(new[] { fire, trade, defense }, research.Queue);
            DemoRunClick(root, "queued-" + trade);
            DemoRunClick(root, "research-earlier");
            Assert.That(root.Q<Button>("research-earlier").enabledSelf, Is.False);
            CollectionAssert.AreEqual(new[] { trade, fire, defense }, research.Queue);
            DemoRunClick(root, "research-later");
            CollectionAssert.AreEqual(new[] { fire, trade, defense }, research.Queue);
            DemoRunClick(root, "research-remove");
            CollectionAssert.AreEqual(new[] { fire, defense }, research.Queue);
            DemoRunClick(root, "research-add");
            foreach (var frame in DemoRunFrames(3)) yield return frame;
            CollectionAssert.AreEqual(new[] { fire, defense, trade }, research.Queue);
            var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(host.World)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, host.World, out var restored, out var reason), Is.True, reason);
            CollectionAssert.AreEqual(research.Queue, restored.Research.Queue);
            DemoRunClick(root, "research-open");
            foreach (var frame in DemoRunFrames(3)) yield return frame;
            DemoRunClick(root, "research-open");
            foreach (var frame in DemoRunFrames(5)) yield return frame;
            DemoRunClick(root, "queued-" + fire);
            DemoRunClick(root, "speed4");
            double until = EditorApplication.timeSinceStartup + 30;
            while (EditorApplication.timeSinceStartup < until &&
                (!research.TryRead(fire, out var live) || live.Work < live.RequiredWork * .08)) yield return null;
            host.SetSimulationSpeed(0);
            Assert.That(research.TryRead(fire, out var current) && current.Work > 0 && !current.IsCompleted, Is.True);
            foreach (var frame in DemoRunFrames(5)) yield return frame;
            Assert.That(root.Q("research-progress").worldBound.width, Is.Positive);
            SaveDemoGame("research-queue.png");
            Assert.That(root.Q("time-controls").worldBound.Overlaps(root.Q("research-actions").worldBound), Is.False);
            foreach (var name in new[] { "research-remove", "research-later", "research-open", "speed1" })
            {
                var control = root.Q<Button>(name);
                var hit = root.panel.Pick(control.worldBound.center);
                Assert.That(hit == control || control.Contains(hit), Is.True, name + " hidden by " + hit?.name);
            }
            foreach (int width in new[] { 2560, 1280 })
            {
                ReleaseDemoCapture();
                BindDemoCapture(host.GetComponent<UIDocument>(), width, width * 9 / 16);
                foreach (var frame in DemoRunFrames(10)) yield return frame;
                CheckStudyCatalog(root);
                Assert.That(root.Q("research-settings").worldBound.Overlaps(root.Q("time-controls").worldBound), Is.False);
                if (width == 2560) SaveDemoGame("research-queue-qhd.png");
            }
            DemoRunClick(root, "research-remove");
            Assert.That(research.TryRead(fire, out var paused) && !paused.IsQueued, Is.True);
            Assert.That(paused.Work, Is.EqualTo(current.Work));
            DemoRunClick(root, "research-open");
            File.WriteAllText(EvidencePath("research-tab.txt"), "PASS project catalog, level gate, queue priority both ways, cancellation, JSON order, live resident progress and retained work.");
        }

        private static void DemoRunClick(VisualElement root, string name)
        {
            var button = root.Query<Button>(name: name).ToList().SingleOrDefault(value => value.enabledInHierarchy);
            Assert.That(button, Is.Not.Null, "Enabled demo control: " + name);
            using var submit = NavigationSubmitEvent.GetPooled(); submit.target = button; button.SendEvent(submit);
        }

        private static IEnumerable DemoRunFrames(int frames)
        { for (int i = 0; i < frames; i++) yield return null; }

        private static IEnumerable DemoRunScene(string scene)
        {
            double deadline = EditorApplication.timeSinceStartup + 30;
            while (SceneManager.GetActiveScene().name != scene)
            {
                Assert.That(EditorApplication.timeSinceStartup, Is.LessThan(deadline), "Expected scene: " + scene);
                yield return null;
            }
            foreach (var frame in DemoRunFrames(20)) yield return frame;
        }

        private static void AssertDemoRunInitial(GridSandboxSaveData initial)
        {
            Assert.That(host.World.DemoEnded, Is.False);
            var actual = host.GetComponent<GridSandboxTools>().CaptureCheckpoint().world;
            Assert.That(actual.calendar.elapsedSeconds, Is.EqualTo(initial.world.calendar.elapsedSeconds).Within(0.0001), "Restart returns to the captured first day.");
            CollectionAssert.AreEquivalent(initial.world.construction.workers.Select(value => value.id), actual.construction.workers.Select(value => value.id));
            foreach (var expected in initial.world.construction.workers)
            {
                var worker = actual.construction.workers.Single(value => value.id == expected.id);
                Assert.That(worker.cell.Coordinate, Is.EqualTo(expected.cell.Coordinate), expected.id);
                Assert.That(worker.body.displayName, Is.EqualTo(expected.body.displayName), expected.id);
            }
            foreach (var expected in initial.world.industry.facilities)
            {
                var facility = actual.industry.facilities.Single(value => value.id == expected.id);
                Assert.That(facility.coreHealth, Is.EqualTo(expected.coreHealth), expected.id);
                CollectionAssert.AreEquivalent(expected.stock.Select(value => (value.item, value.count)), facility.stock.Select(value => (value.item, value.count)), expected.id);
            }
            foreach (var expected in initial.world.residents.actors)
                CollectionAssert.AreEquivalent(expected.traits, actual.residents.actors.Single(value => value.id == expected.id).traits, expected.id);
        }

        private static void AssertBeastfolkDyes(DungeonStory.World.Residents.CharacterDyes dyes)
        {
            Assert.That(dyes.Hair, Is.InRange(0, 15));
            Assert.That(dyes.Cloth, Is.InRange(0, 15));
            Assert.That(dyes.Trousers, Is.InRange(0, 15));
            Assert.That(dyes.Accent, Is.InRange(0, 15));
            Assert.That(dyes.Metal, Is.EqualTo(-1));
            Assert.That(dyes.Leather, Is.EqualTo(-1));
        }

        private static IEnumerable CaptureDemoSpecies(DemoScenarioSO scenario)
        {
            using var log = new StreamWriter(EvidencePath("species.txt")) { AutoFlush = true };
            var world = host.World;
            var party = world.Construction.Workforce.WorkerSnapshots.ToArray();
            Assert.That(party, Has.Length.EqualTo(3));
            var data = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
            Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out var restored, out var failure), Is.True, failure);
            foreach (var worker in party)
            {
                string id = worker.Id;
                Assert.That(world.Appearance.TryRead(id, out var look), Is.True, id);
                Assert.That(look.Species, Is.EqualTo("beastfolk"), id);
                Assert.That(restored.Appearance.TryRead(id, out var reloaded), Is.True, id);
                Assert.That((reloaded.Species, reloaded.Form), Is.EqualTo((look.Species, look.Form)), id);
                Assert.That(look.SeparateClothDyes, Is.True, id);
                AssertBeastfolkDyes(look.Dyes);
                Assert.That(reloaded.Dyes, Is.EqualTo(look.Dyes), id);
                var items = world.EquipmentQuery.ReadLoadout(id);
                Assert.That(items.Count, Is.Positive, id);
                CollectionAssert.AreEquivalent(items.Select(x => x.Instance), restored.EquipmentQuery.ReadLoadout(id).Select(x => x.Instance), id);
                log.WriteLine($"PASS {id} {look.Species} {look.Form} hair={look.Dyes.Hair} shirt={look.Dyes.Cloth} trousers={look.Dyes.Trousers} accent={look.Dyes.Accent} equipment={items.Count} after reroll and JSON reload");
            }
            void Focus(float x, float y)
            {
                host.WorldCamera.orthographicSize = 3.6f;
                host.WorldCamera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x + .5f, y + 1.5f, -10));
            }
            Focus(party.Average(w => (float)w.Cell.X), party.Average(w => (float)w.Cell.Y));
            foreach (var frame in DemoRunFrames(16)) yield return frame;
            SaveDemoGame("beastfolk-start.png");

            var models = party.Select(w => w.Id).ToArray();
            void SetLook(string id, CharacterDyes dyes)
            {
                Assert.That(world.Appearance.TryDye(id, dyes, out string reason), Is.True, reason);
            }
            // Reuse actual starting equipment with constant fabrics for comparing all fur colors.
            foreach (var id in models) SetLook(id, CharacterDyes.Original);
            CaptureCurrentRow(world, models, "undyed.png");
            for (int hair = 0; hair < 16; hair++)
            {
                foreach (var id in models) SetLook(id, new CharacterDyes(6, -1, -1, hair, 8, 14));
                CaptureCurrentRow(world, models, $"fur-{hair:D2}.png");
            }
            foreach (var id in models)
            {
                Assert.That(restored.Appearance.TryRead(id, out var initial), Is.True);
                SetLook(id, initial.Dyes);
            }
            log.WriteLine("PASS captured original and 16 fur colors in the character renderer");

            var root = host.GetComponent<UIDocument>().rootVisualElement;
            string model = models[0];
            Assert.That(world.Appearance.TryRead(model, out var before), Is.True);
            DemoRunClick(root, "colonist-" + model);
            DemoRunClick(root, "inspect-tab-equipment");
            foreach (var frame in DemoRunFrames(8)) yield return frame;
            var dyeUi = OpenDyeWorkbenchForUi(model); while (dyeUi.MoveNext()) yield return dyeUi.Current;
            foreach (var frame in DemoRunFrames(5)) yield return frame;
            var material = root.Q<DropdownField>("dye-material");
            Assert.That(material, Is.Not.Null);
            Assert.That(material.worldBound.width, Is.Positive);
            var colors = before.Dyes;
            foreach (string channel in new[] { "상의", "하의", "보조색" })
            {
                material.value = channel;
                int row = (channel == "상의" ? colors.Cloth : channel == "하의" ? colors.Trousers : colors.Accent);
                int choice = (row + 1) % 16;
                DemoRunClick(root, "dye-color-" + choice);
                Assert.That(world.Appearance.TryRead(model, out var dyed), Is.True);
                Assert.That(dyed.Dyes, Is.EqualTo(new CharacterDyes(channel == "상의" ? choice : colors.Cloth, colors.Metal,
                    colors.Leather, colors.Hair, channel == "하의" ? choice : colors.Trousers, channel == "보조색" ? choice : colors.Accent)), channel);
                DemoRunClick(root, "dye-original");
                Assert.That(world.Appearance.TryRead(model, out var reset), Is.True);
                Assert.That(reset.Dyes, Is.EqualTo(new CharacterDyes(channel == "상의" ? -1 : colors.Cloth, colors.Metal,
                    colors.Leather, colors.Hair, channel == "하의" ? -1 : colors.Trousers, channel == "보조색" ? -1 : colors.Accent)), channel);
                DemoRunClick(root, "dye-color-" + row);
                Assert.That(world.Appearance.TryRead(model, out var back) && back.Dyes.Equals(colors), Is.True, channel);
                log.WriteLine("PASS dye-workbench " + channel + " dye, original and restore");
            }
            foreach (var frame in DemoRunFrames(8)) yield return frame;
            SaveDemoGame("beastfolk-dye-ui.png");

            // An actual pre-change raid checkpoint exercises both the retired body and the attacking faction.
            var tools = host.GetComponent<GridSandboxTools>();
            var scene = tools.CaptureCheckpoint();
            scene.world = JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(System.Environment.GetEnvironmentVariable("DUNGEONSTORY_MAP_RAID")));
            scene.speed = 0;
            var old = scene.world.construction.workers.First(w => w.body.appearance.species == "slime");
            var original = scene.world.construction.workers.First(w => w.body.appearance.species == "beastfolk" &&
                w.body.appearance.hair == -1 && w.body.appearance.cloth == -1);
            tools.PrepareCheckpoint(scene, scenario, out _)();
            Assert.That(host.World.Appearance.TryRead(original.id, out var undyed), Is.True);
            Assert.That(undyed.Dyes, Is.EqualTo(DungeonStory.World.Residents.CharacterDyes.Original));
            log.WriteLine($"PASS earlier beastfolk {original.id} retained original colors");
            Assert.That(host.World.Appearance.TryRead(old.id, out var saved), Is.True);
            // Appearance.Form is age-dependent. Compare the persisted base form with its saved counterpart.
            var roundTrip = tools.CaptureCheckpoint().world.construction.workers.Single(w => w.id == old.id).body;
            Assert.That(JsonUtility.ToJson(roundTrip.appearance), Is.EqualTo(JsonUtility.ToJson(old.body.appearance)));
            Assert.That(roundTrip.ageYears, Is.EqualTo(old.body.ageYears).Within(.00001));
            Assert.That(saved.Species, Is.EqualTo(old.body.appearance.species));
            Assert.That(host.World.Bodies.ReadBodyPlan(old.id), Is.EqualTo(old.body.planId));
            Assert.That(saved.Form, Is.EqualTo("slime/adult-male"), "Adult male in the legacy raid fixture");
            log.WriteLine($"PASS legacy save {old.id} base={roundTrip.appearance.form} live={saved.Form} age={roundTrip.ageYears:F3} {old.body.planId}");
            Assert.That(host.World.Defense.ActiveCount, Is.Positive);
            for (int i = 0; i < host.World.Defense.ActiveCount; i++)
            {
                var actor = host.World.Defense.ReadInvader(i);
                Assert.That(host.World.Appearance.TryRead(actor.CharacterId, out var invader), Is.True);
                Assert.That(invader.Species, Is.EqualTo("human"), actor.CharacterId);
                log.WriteLine($"PASS invader {actor.CharacterId} {invader.Form}");
            }
            var enemy = host.World.Defense.ReadInvader(0);
            Focus(enemy.Cell.X, enemy.Cell.Y);
            foreach (var frame in DemoRunFrames(16)) yield return frame;
            SaveDemoGame("human-raiders.png");
        }

        private sealed class StartingTerrainCoverage
        {
            internal readonly HashSet<string> Layouts = new(StringComparer.Ordinal);
            internal readonly HashSet<string> Captures = new(StringComparer.Ordinal);
            internal bool ShallowLakeFirst, DeepLakeFirst, Bridge, Mined;
            internal bool Complete => Layouts.Count == 6 && ShallowLakeFirst && DeepLakeFirst && Bridge;
        }

        private static IEnumerator CaptureDemoRun()
        {
            using var scope = new DemoVerificationSaveScope();
            var coverage = new StartingTerrainCoverage();
            for (int seed = 61429; seed < 61477; seed++)
            {
                foreach (var frame in CaptureDemoRunSeed(scope, seed, coverage)) yield return frame;
                if (!TerrainProof) yield break;
                if (coverage.Complete)
                {
                    Debug.Log($"Terrain Play proof complete: all six layouts, shallow/deep lake-first and first deep bridge verified by seed {seed}; remaining seeds skipped. " + string.Join(", ", coverage.Layouts.OrderBy(value => value)));
                    yield break;
                }
            }
            Assert.Fail($"The 48 actual new-game seeds 61429..61476 did not cover all requested terrain cases: shallowLakeFirst={coverage.ShallowLakeFirst},deepLakeFirst={coverage.DeepLakeFirst},bridge={coverage.Bridge}. Observed: " + string.Join(", ", coverage.Layouts.OrderBy(value => value)));
        }

        private static IEnumerable CaptureDemoRunSeed(DemoVerificationSaveScope scope, int seed, StartingTerrainCoverage coverage)
        {
            try
            {
                foreach (var frame in DemoRunFrames(25)) yield return frame;
                var document = Object.FindFirstObjectByType<DemoStartFlow>().GetComponent<UIDocument>();
                var root = document.rootVisualElement;
                BindDemoCapture(document);
                foreach (var frame in DemoRunFrames(12)) yield return frame;
                SaveDemoUi("demo-run-title.png");
                DemoRunClick(root, "new-game"); root.Q<TextField>("seed-field").value = seed.ToString(System.Globalization.CultureInfo.InvariantCulture); DemoRunClick(root, "generate-map");
                foreach (var frame in DemoRunFrames(12)) yield return frame;
                var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>("Assets/Settings/World/Demo/DemoCatalog.asset");
                var region = catalog.CreateRegion(seed);
                var home = region.Cells.Select(value => value.Cell).First(value => value != region.Home && region.CanSettleAt(value, out _));
                var chart = root.Q("map-chart");
                var projection = new CampaignMapProjection(region, new Rect(0, 0, chart.contentRect.width, chart.contentRect.height));
                using (var pointer = PointerDownEvent.GetPooled(new Event { type = EventType.MouseDown, button = 0, mousePosition = chart.LocalToWorld(projection.Center(home)) }))
                { pointer.target = chart; chart.SendEvent(pointer); }
                DemoRunClick(root, "choose-residents");
                if (SpeciesProof)
                {
                    foreach (var frame in DemoRunFrames(12)) yield return frame;
                    SaveDemoUi("beastfolk-before-reroll.png");
                }
                DemoRunClick(root, SpeciesProof ? "reroll-all" : "reroll-one");
                if (SpeciesProof)
                {
                    foreach (var frame in DemoRunFrames(12)) yield return frame;
                    SaveDemoUi("beastfolk-roster.png");
                }
                string resident = (string)root.Q<Label>("resident-name").userData;
                string displayedResident = root.Q<Label>("resident-name").text;
                var proficiency = CheckStartingLevels(root, scope.Scenario);
                ReleaseDemoCapture(); DemoRunClick(root, "begin-game");
                foreach (var frame in DemoRunScene("Demo")) yield return frame;
                host = Object.FindFirstObjectByType<GridWorldBehaviour>(); host.SetSimulationSpeed(0);
                root = host.GetComponent<UIDocument>().rootVisualElement; BindDemoCapture(host.GetComponent<UIDocument>(), 1280, 720);
                Assert.That(host.World.Campaign.Region.Home, Is.EqualTo(home));
                Assert.That(host.GetComponent<GridSandboxTools>().SavePath, Is.EqualTo(scope.Files.Current));
                if (StockProof)
                {
                    foreach (var frame in CaptureStockHud(scope.Scenario, root)) yield return frame;
                    yield break;
                }
                if (SpeciesProof)
                {
                    foreach (var frame in CaptureDemoSpecies(scope.Scenario)) yield return frame;
                    yield break;
                }
                if (FieldProof)
                {
                    foreach (var frame in CaptureFieldWork(scope.Scenario)) yield return frame;
                    yield break;
                }
                if (TerrainProof)
                {
                    foreach (var frame in DemoRunFrames(15)) yield return frame;
                    var (layoutCase, firstWater, depth, lake) = VerifyStartingResources(host.World);
                    Runtime.GridWorld bridgeWorld = null;
                    coverage.Layouts.Add(layoutCase);
                    bool deep = depth >= 1;
                    bool lakeFirst = layoutCase.EndsWith("-lake-first", StringComparison.Ordinal);
                    if (lakeFirst)
                    {
                        if (deep)
                        {
                            coverage.DeepLakeFirst = true;
                            if (!coverage.Bridge)
                            {
                                bridgeWorld = VerifyStartingLakeBridge(host.World, firstWater, lake);
                                coverage.Bridge = true;
                            }
                        }
                        else coverage.ShallowLakeFirst = true;
                    }
                    string depthKind = deep ? "deep" : "shallow";
                    if (coverage.Captures.Add(layoutCase + "-" + depthKind))
                    {
                        string prefix = $"terrain-{seed}-{layoutCase}-depth-{depthKind}-";
                        SaveDemoGame(prefix + "start.png");
                        var camera = host.WorldCamera;
                        camera.orthographicSize = 5;
                        var toolsForSites = host.GetComponent<GridSandboxTools>();
                        camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(firstWater.X + .5f, firstWater.Y + 2, -10));
                        foreach (var frame in DemoRunFrames(8)) yield return frame;
                        SaveDemoGame(prefix + "first-lake.png");
                        foreach (var site in host.World.NaturalResourceSites.Where(s => s.Id.EndsWith("/0", StringComparison.Ordinal)))
                        {
                            var face = new Spatial.CellCoord(site.Cell.X, site.Cell.Y + 1);
                            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(
                                new Vector3(face.X + .5f, face.Y + 2, -10));
                            foreach (var frame in DemoRunFrames(8)) yield return frame;
                            toolsForSites.SendMessage("Apply", face, SendMessageOptions.RequireReceiver);
                            foreach (var frame in DemoRunFrames(3)) yield return frame;
                            SaveDemoGame(prefix + (site.PumpOnlyLiquid ? "water-selected.png" : "entrance.png"));
                            var label = root.Q<Label>("status").text;
                            Assert.That(label, Does.Contain(site.PumpOnlyLiquid ? "지하수 펌프" : "광맥 추출기"));
                            if (!site.PumpOnlyLiquid)
                            {
                                toolsForSites.SendMessage("Apply", site.Cell, SendMessageOptions.RequireReceiver);
                                foreach (var frame in DemoRunFrames(3)) yield return frame;
                                Assert.That(root.Q<Label>("selection-summary").text, Does.Contain("굴착 시"));
                                Assert.That(root.Q<Label>("status").text, Does.Contain("광맥 추출기").And.Not.Contain("굴착 시"));
                                camera.orthographicSize = 2.8f;
                                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(
                                    new Vector3(site.Cell.X + .5f, site.Cell.Y + 1, -10));
                                foreach (var frame in DemoRunFrames(6)) yield return frame;
                                SaveDemoGame(prefix + "ore-seam.png");
                                camera.orthographicSize = 5;
                            }
                        }
                    }
                    VerifyInitialDiscoveries(host.World);
                    if (!coverage.Mined)
                    {
                        var mined = VerifyStartingOreMining(host.World);
                        coverage.Mined = true;
                        var extractor = mined.Facilities.Definitions.Single(d => d.Id == "demo-site-extractor");
                        var cell = FirstStartingSite(mined, extractor.Extraction.SiteDefinition).Cell;
                        host.ReplaceWorld(mined, host.Coordinates);
                        host.SetSimulationSpeed(0);
                        host.WorldCamera.orthographicSize = 2.8f;
                        host.WorldCamera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(
                            new Vector3(cell.X + .5f, cell.Y + 1, -10));
                        foreach (var frame in DemoRunFrames(10)) yield return frame;
                        host.GetComponent<GridSandboxTools>().SendMessage("Apply", cell, SendMessageOptions.RequireReceiver);
                        foreach (var frame in DemoRunFrames(3)) yield return frame;
                        SaveDemoGame($"terrain-{seed}-ore-mined.png");
                        Assert.That(root.Q<Label>("status").text, Does.Not.Contain("굴착 시"));
                        Assert.That(root.Q<Label>("selection-summary").text, Does.Not.Contain("굴착 시"));
                    }
                    if (bridgeWorld != null)
                    {
                        host.ReplaceWorld(bridgeWorld, host.Coordinates);
                        host.SetSimulationSpeed(0);
                        host.WorldCamera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(
                            new Vector3(firstWater.X + .5f, firstWater.Y + 2, -10));
                        foreach (var frame in DemoRunFrames(10)) yield return frame;
                        SaveDemoGame($"terrain-{seed}-bridge-complete.png");
                    }
                    Debug.Log($"Terrain Play layout {coverage.Layouts.Count}/6 verified: {layoutCase},depth={depth:R},seed={seed}; shallowLakeFirst={coverage.ShallowLakeFirst},deepLakeFirst={coverage.DeepLakeFirst},bridge={coverage.Bridge}.");
                    if (!coverage.Complete)
                    {
                        root.Q<Foldout>("game-menu").value = true;
                        DemoRunClick(root, "demo-return-title");
                        ReleaseDemoCapture();
                        DemoRunClick(root, "demo-return-unsaved");
                        foreach (var frame in DemoRunScene("DemoTitle")) yield return frame;
                    }
                    yield break;
                }
                if (RaidProof)
                {
                    foreach (var frame in CaptureRaidHud(scope.Scenario, root)) yield return frame;
                    yield break;
                }
                foreach (var frame in DemoRunFrames(6)) yield return frame;
                Assert.That(root.Q("demo-core-focus").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(root.Q<Label>("core-level").text, Is.EqualTo("던전석 Lv.1"));
                Assert.That(root.Q<Button>("demo-core-focus").tooltip, Does.Contain("던전석 Lv.3").And.Contain("거처와 비축"));
                Assert.That(root.Q("demo-core-focus").worldBound.yMax, Is.LessThanOrEqualTo(root.Q("resource-list").worldBound.yMin));
                var researchTabBounds = root.Q("research-open").worldBound;
                foreach (var frame in CheckResearchHint(root)) yield return frame;
                SaveDemoGame("demo-first-day.png");
                DemoRunClick(root, "demo-core-focus");
                foreach (var frame in DemoRunFrames(6)) yield return frame;
                Assert.That(host.GetComponent<GridSandboxTools>().SelectedFacilityId, Is.EqualTo("demo-dungeon-stone"));
                Assert.That(root.Q<Label>("selection-summary").text, Is.EqualTo("던전석"));
                Assert.That(root.Q<Label>("selection-facts").text, Does.Contain("Lv.1").And.Contain("체력"));
                Assert.That(root.Q("research-settings").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q("facility-controls").Q("research-settings"), Is.Null);
                Assert.That(root.Q("facility-upgrade").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                foreach (string key in new[] { "shop-operations", "logistics-settings", "facility-remove" })
                    Assert.That(root.Q(key).resolvedStyle.display, Is.EqualTo(DisplayStyle.None), key);
                SaveDemoGame("research-core.png");
                DemoRunClick(root, "research-open");
                foreach (var frame in DemoRunFrames(8)) yield return frame;
                Assert.That(root.Q("research-settings").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(root.Q("first-research-hint"), Is.Null);
                Assert.That(root.Q("research-open").ClassListContains("first-research"), Is.False);
                Assert.That(root.Q("research-open").worldBound, Is.EqualTo(researchTabBounds),
                    "Opening research must not shift adjacent tabs.");
                CheckStudyCatalog(root);
                SelectStudy(root, "research:core-shelter");
                foreach (var frame in DemoRunFrames(4)) yield return frame;
                Assert.That(root.Q<Button>("research-add").enabledSelf, Is.True);
                Assert.That(root.Q("research-unlocks").Query<Label>().ToList().Any(l => l.text.Contains("석재절단기")), Is.True);
                SaveDemoGame("demo-first-research.png");
                Assert.That(root.Q("research-unlocks").Query<Label>().ToList().Any(l => l.text.Contains("FacilityBlueprintSO")), Is.False);
                Assert.That(root.Q("research-unlocks").worldBound.yMax, Is.LessThanOrEqualTo(root.Q("research-add").worldBound.yMin),
                    "First research unlock list must fit above its action");
                Assert.That(root.Q("research-settings").worldBound.Overlaps(root.Q("time-controls").worldBound), Is.False);
                Assert.That(root.Q("research-settings").worldBound.Overlaps(root.Q("calendar-clock-row").worldBound), Is.False);
                SelectStudy(root, "research:core-upgrade-foundation");
                Assert.That(root.Q<Button>("research-add").enabledSelf, Is.False);
                Assert.That(root.Q<Label>("research-requires").text, Does.Contain("거처와 비축"));
                DemoRunClick(root, "study-level-1");
                foreach (var frame in DemoRunFrames(5)) yield return frame;
                CheckStudyCatalog(root);
                SelectStudy(root, "research:field-medicine");
                Assert.That(root.Q<Button>("research-add").enabledSelf, Is.False);
                foreach (var frame in DemoRunFrames(3)) yield return frame;
                SaveDemoGame("research-next-level.png");
                DemoRunClick(root, "research-open");
                DemoRunClick(root, "facility-panel");
                foreach (var frame in DemoRunFrames(5)) yield return frame;
                var extractorTile = root.Q<Button>("build-demo-site-extractor");
                Assert.That(extractorTile.Q<Label>(className:"build-caption").text, Does.Contain("광맥 추출기").And.Contain("던전석 Lv.2"));
                Assert.That(extractorTile.enabledInHierarchy, Is.False);
                root.Q<ScrollView>("build-scroll").ScrollTo(extractorTile);
                foreach (var frame in DemoRunFrames(5)) yield return frame;
                Assert.That(root.Q("first-research-hint"), Is.Null);
                SaveDemoGame("demo-locked-build.png");
                host.GetComponent<GridSandboxTools>().DismissFacilityPanel();
                root.Q<Foldout>("game-menu").value = true; DemoRunClick(root, "save");
                Assert.That(File.Exists(scope.Files.Current), Is.True, root.Q<Label>("demo-description")?.text ?? "The actual menu writes the separate demo slot.");
                Assert.That(File.Exists(scope.Files.Original), Is.False);
                scope.Files.Read(scope.Files.Current, out string initialText);
                Assert.That(initialText, Is.Not.Null.And.Not.Empty);
                var initial = DemoSaveFile.Thaw(initialText);
                foreach (var frame in DemoRunFrames(8)) yield return frame;
                SaveDemoGame("demo-run-saved.png");

                double before = host.World.Facilities.SimulatedSeconds;
                host.SetSimulationSpeed(1);
                double advanceDeadline = EditorApplication.timeSinceStartup + 10;
                while (host.World.Facilities.SimulatedSeconds <= before + .2)
                { Assert.That(EditorApplication.timeSinceStartup, Is.LessThan(advanceDeadline)); yield return null; }
                host.SetSimulationSpeed(3);
                var unchanged = host.World;
                root.Q<Foldout>("game-menu").value = true; DemoRunClick(root, "demo-restart");
                Assert.That(host.GameplayBlocked, Is.True);
                double promptSteps = host.World.Facilities.SimulatedSeconds;
                foreach (var frame in DemoRunFrames(8)) yield return frame;
                Assert.That(host.World.Facilities.SimulatedSeconds, Is.EqualTo(promptSteps), "The restart prompt pauses simulation.");
                SaveDemoGame("demo-run-restart-confirm.png");
                DemoRunClick(root, "demo-cancel"); Assert.That(host.SimulationSpeed, Is.EqualTo(3));
                host.SetSimulationSpeed(0); Assert.That(host.World, Is.SameAs(unchanged));
                root.Q<Foldout>("game-menu").value = true; DemoRunClick(root, "demo-restart"); DemoRunClick(root, "demo-restart-confirm");
                host.SetSimulationSpeed(0); AssertDemoRunInitial(initial);
                Assert.That(host.World.CharacterDisplayName(resident), Is.EqualTo(displayedResident));
                foreach (var value in proficiency) { Assert.That(host.World.TryReadProficiency(resident, value.Key, out double xp), Is.True); Assert.That(xp, Is.EqualTo(value.Value)); }
                foreach (var frame in DemoRunFrames(8)) yield return frame;
                Assert.That(root.Q("first-research-hint"), Is.Null);
                SaveDemoGame("demo-run-restarted.png");

                byte[] originalCurrent = File.ReadAllBytes(scope.Files.Current);
                root.Q<Foldout>("game-menu").value = true; DemoRunClick(root, "save"); DemoRunClick(root, "demo-cancel");
                CollectionAssert.AreEqual(originalCurrent, File.ReadAllBytes(scope.Files.Current), "Overwrite cancellation preserves the current save.");
                root.Q<Foldout>("game-menu").value = true; DemoRunClick(root, "save"); DemoRunClick(root, "demo-overwrite");
                Assert.That(File.Exists(scope.Files.Backup), Is.True);
                CollectionAssert.AreEqual(originalCurrent, File.ReadAllBytes(scope.Files.Backup), "Successful replacement retains the previous normal file.");
                root.Q<Foldout>("game-menu").value = true; DemoRunClick(root, "demo-return-title"); DemoRunClick(root, "demo-cancel");
                Assert.That(SceneManager.GetActiveScene().name, Is.EqualTo("Demo"));
                root.Q<Foldout>("game-menu").value = true; DemoRunClick(root, "demo-return-title");
                DemoRunClick(root, "demo-save-return");
                Assert.That(root.Q<Label>("demo-description").text, Does.Contain("일차").And.Contain("던전석 Lv.1"));
                foreach (var frame in DemoRunFrames(6)) yield return frame;
                SaveDemoGame("demo-run-save-return.png");
                ReleaseDemoCapture(); DemoRunClick(root, "demo-overwrite");
                foreach (var frame in DemoRunScene("DemoTitle")) yield return frame;
                document = Object.FindFirstObjectByType<DemoStartFlow>().GetComponent<UIDocument>(); root = document.rootVisualElement;
                BindDemoCapture(document); DemoRunClick(root, "continue-game");
                foreach (var frame in DemoRunFrames(8)) yield return frame;
                SaveDemoUi("demo-run-save-selection.png");
                ReleaseDemoCapture(); DemoRunClick(root, "demo-load-current");
                foreach (var frame in DemoRunScene("Demo")) yield return frame;
                host = Object.FindFirstObjectByType<GridWorldBehaviour>(); host.SetSimulationSpeed(0);
                root = host.GetComponent<UIDocument>().rootVisualElement; BindDemoCapture(host.GetComponent<UIDocument>(), 1280, 720);
                AssertDemoRunInitial(initial);
                root.Q<Foldout>("game-menu").value = true; DemoRunClick(root, "load"); DemoRunClick(root, "demo-load-current");
                foreach (var frame in DemoRunFrames(8)) yield return frame;
                SaveDemoGame("demo-run-load-confirm.png");
                DemoRunClick(root, "demo-load-confirm"); host.SetSimulationSpeed(0); AssertDemoRunInitial(initial);

                // Model the old v125 format with no start record, then exercise the new stage constraints.
                GridSandboxSaveFile.Write(scope.Files.Original, initial);
                byte[] legacyBytes = File.ReadAllBytes(scope.Files.Original);
                void LoadFromMenu(string file)
                {
                    root.Q<Foldout>("game-menu").value = true;
                    DemoRunClick(root, "load"); DemoRunClick(root, file); DemoRunClick(root, "demo-load-confirm");
                    host.SetSimulationSpeed(0);
                }
                LoadFromMenu("demo-load-original");
                AssertDemoRunInitial(initial);
                root.Q<Foldout>("game-menu").value = true; DemoRunClick(root, "demo-restart");
                Assert.That(root.Q<Button>("demo-new-story"), Is.Not.Null);
                DemoRunClick(root, "demo-cancel");
                CollectionAssert.AreEqual(legacyBytes, File.ReadAllBytes(scope.Files.Original));
                LoadFromMenu("demo-load-backup");
                Assert.That(host.World.DemoEnded, Is.False);
                var previous = host.World;
                foreach (bool complete in new[] { false, true })
                {
                    var old = DemoSaveFile.Thaw(initialText);
                    const string field = "research:field-medicine";
                    if (complete)
                        old.world.research.completed = new[] { new ResearchCheckpoint.Completion
                            { project = field, station = "legacy-station", worker = resident } };
                    else old.world.research.progress = new[] { new ResearchCheckpoint.Progress { project = field, work = 1 } };
                    GridSandboxSaveFile.Write(scope.Files.Original, old);
                    var original = File.ReadAllBytes(scope.Files.Original);
                    LoadFromMenu("demo-load-original");
                    Assert.That(host.World, Is.SameAs(previous));
                    Assert.That(root.Q<Label>("demo-description")?.text, Does.Contain("연구"));
                    DemoRunClick(root, "demo-cancel");
                    CollectionAssert.AreEqual(original, File.ReadAllBytes(scope.Files.Original));
                }
                File.WriteAllText(EvidencePath("demo-legacy-check.txt"),
                    "PASS synthetic v125 unstarted load, unavailable same-start restart, explicit backup, guarded pre-Iron progress and completion of field medicine. Original and active world preserved.\n");

                // A typed zero-HP save is a restoration fixture, not a live damage or defeat-combat proof.
                var zeroHealth = scope.Files.Read(scope.Files.Current, out string savedInitial);
                var core = zeroHealth.world.industry.facilities.Single(value => host.World.Facilities.TryGetSnapshot(value.id, out var facility) && facility.Definition.CoreCapacity > 0);
                core.coreHealth = 1;
                host.GetComponent<GridSandboxTools>().PrepareCheckpoint(zeroHealth, scope.Scenario, out _)();
                host.SetSimulationSpeed(0);
                foreach (var frame in DemoRunFrames(8)) yield return frame;
                Assert.That(root.Q("demo-core-focus").ClassListContains("core-critical"), Is.True);
                var health=root.Q<Label>("core-health");
                Assert.That(health.text, Does.Contain("위급").And.Contain("1 / "));
                Assert.That(health.parent.worldBound.xMin,Is.GreaterThanOrEqualTo(root.Q<Label>("core-level").worldBound.xMax));
                Assert.That(health.worldBound.xMax,Is.LessThanOrEqualTo(root.Q("demo-core-focus").worldBound.xMax));
                Assert.That(host.World.DemoEnded, Is.False);
                SaveDemoGame("demo-core-critical.png");
                core.coreHealth = 0;
                scope.Files.Save(zeroHealth, savedInitial, true, (candidate, start) =>
                {
                    Assert.That(start, Is.Not.Null.And.Not.Empty);
                    host.GetComponent<GridSandboxTools>().PrepareCheckpoint(candidate, scope.Scenario, out _);
                });
                var oldCapture = Time.captureDeltaTime;
                try
                {
                    Time.captureFramerate = 20;
                    root.Q<Foldout>("game-menu").value = true; DemoRunClick(root, "load"); DemoRunClick(root, "demo-load-current"); DemoRunClick(root, "demo-load-confirm");
                    double frozen = host.World.Facilities.SimulatedSeconds;
                    var previousFrame = Time.frameCount;
                    int captured = 0;
                    while (root.Q("ending-choices")?.Q<Button>("demo-restart")?.enabledInHierarchy != true)
                    {
                        yield return null;
                        if (Time.frameCount == previousFrame || root.Q("core-fracture") == null) continue;
                        previousFrame = Time.frameCount;
                        Assert.That(host.World.Facilities.SimulatedSeconds, Is.EqualTo(frozen));
                        Assert.That(host.SimulationSpeed, Is.Zero);
                        Assert.That(captured, Is.LessThan(90), "Defeat must finish while simulation is stopped.");
                        SaveDemoGame($"fracture-{captured++:000}.png");
                    }
                    Assert.That(captured, Is.InRange(59, 61), "Three seconds at 20 captured frames per second.");
                    File.WriteAllText(EvidencePath("defeat-timing.txt"), $"Unity capture FPS={Time.captureFramerate}, frames={captured}, simulation seconds advanced={host.World.Facilities.SimulatedSeconds - frozen}.");
                }
                finally { Time.captureDeltaTime = oldCapture; }
                foreach (var frame in DemoRunFrames(6)) yield return frame;
                Assert.That(host.World.DemoLost, Is.True); Assert.That(host.SimulationSpeed, Is.Zero);
                var fracture = root.Q("core-fracture");
                Assert.That(fracture, Is.Not.Null);
                var defeatResult = fracture.Q<Label>("demo-result");
                Assert.That(defeatResult, Is.Not.Null);
                Assert.That(defeatResult.text, Does.Contain("패배"));
                Assert.That(root.Q("demo-card"), Is.Null);
                Assert.That(root.Q("demo-dialog"), Is.Null);
                var endingChoices = fracture.Q("ending-choices");
                Assert.That(endingChoices, Is.Not.Null);
                var endingButtons = new[] { "demo-restart", "demo-load", "demo-return-unsaved" }
                    .Select(name => endingChoices.Q<Button>(name)).ToArray();
                CollectionAssert.AreEquivalent(new[] { "demo-restart", "demo-load", "demo-return-unsaved" },
                    endingChoices.Query<Button>().ToList().Select(button => button.name));
                for (int i = 0; i < endingButtons.Length; i++)
                {
                    Assert.That(endingButtons[i], Is.Not.Null);
                    Assert.That(endingButtons[i].enabledInHierarchy, Is.True);
                    Assert.That(endingButtons[i].worldBound.yMin, Is.GreaterThanOrEqualTo(defeatResult.worldBound.yMax));
                    if (i == 0) continue;
                    Assert.That(endingButtons[i].worldBound.xMin, Is.GreaterThanOrEqualTo(endingButtons[i - 1].worldBound.xMax));
                    Assert.That(endingButtons[i].worldBound.yMin, Is.EqualTo(endingButtons[0].worldBound.yMin).Within(1));
                }
                double endedSteps = host.World.Facilities.SimulatedSeconds;
                host.SetSimulationSpeed(4);
                foreach (var frame in DemoRunFrames(12)) yield return frame;
                Assert.That(host.World.Facilities.SimulatedSeconds, Is.EqualTo(endedSteps)); Assert.That(host.SimulationSpeed, Is.Zero);
                SaveDemoGame("demo-run-defeat-restored.png");
                byte[] endedSave = File.ReadAllBytes(scope.Files.Current);
                var endedWorld = host.World;
                var endedCamera = host.WorldCamera.transform.position;
                float endedSize = host.WorldCamera.orthographicSize;
                DemoRunClick(root, "demo-load");
                Assert.That(root.Q<Button>("demo-load-current"), Is.Not.Null);
                DemoRunClick(root, "demo-cancel");
                foreach (var frame in DemoRunFrames(6)) yield return frame;
                Assert.That(host.World, Is.SameAs(endedWorld));
                Assert.That(root.Q("core-fracture"), Is.SameAs(fracture));
                Assert.That(root.Q("ending-choices"), Is.SameAs(endingChoices));
                Assert.That(root.Q("demo-card"), Is.Null);
                Assert.That(root.Q("demo-dialog"), Is.Null);
                Assert.That(Vector3.Distance(host.WorldCamera.transform.position, endedCamera), Is.LessThan(.0001f));
                Assert.That(host.WorldCamera.orthographicSize, Is.EqualTo(endedSize).Within(.0001f));
                Assert.That(host.World.Facilities.SimulatedSeconds, Is.EqualTo(endedSteps));
                Assert.That((root.panel.focusController.focusedElement as VisualElement)?.name, Is.EqualTo("demo-load"));
                Assert.That(endingButtons[1].enabledInHierarchy, Is.True);
                CollectionAssert.AreEqual(endedSave, File.ReadAllBytes(scope.Files.Current), "Cancelling the result load picker preserves the defeated checkpoint.");
                SaveDemoGame("demo-run-defeat-load-cancelled.png");
                DemoRunClick(root, "demo-restart"); host.SetSimulationSpeed(0); AssertDemoRunInitial(initial);
                CollectionAssert.AreEqual(endedSave, File.ReadAllBytes(scope.Files.Current), "Result restart must not save over the defeated checkpoint.");
                foreach (var frame in DemoRunFrames(8)) yield return frame;
                Assert.That(root.Q("core-fracture"), Is.Null);
                Assert.That(root.Q("toolbar").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                SaveDemoGame("demo-run-defeat-restarted.png");

                // The same run creates these trial checkpoints from the configured demo with live resident actions.
                VerifyFirstStoneBatch(scope.Scenario);
                RunPlateTrial();
                var tools = host.GetComponent<GridSandboxTools>();
                var scene = tools.CaptureCheckpoint();
                scene.speed = 0;
                void RestoreTrial(string phase)
                {
                    scene.world = JsonUtility.FromJson<GridWorldSaveData>(File.ReadAllText(EvidencePath("demo-plate-" + phase + ".json")));
                    tools.PrepareCheckpoint(scene, scope.Scenario, out _)();
                }
                IEnumerable InspectCore()
                {
                    const string coreId = "demo-dungeon-stone";
                    Assert.That(host.World.Facilities.TryGetSnapshot(coreId, out var stone), Is.True);
                    host.WorldCamera.orthographicSize = 6;
                    host.WorldCamera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(
                        new Vector3(stone.Cell.X, stone.Cell.Y + 2.5f, -10));
                    foreach (var frame in DemoRunFrames(6)) yield return frame;
                    var point = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(stone.Cell.X + .5f, stone.Cell.Y + .5f, 0));
                    Assert.That(host.Selection.TrySelect(point), Is.True);
                    tools.SendMessage("Apply", host.Selection.SelectedCell.Value, SendMessageOptions.RequireReceiver);
                    foreach (var frame in DemoRunFrames(6)) yield return frame;
                    for (int i = 0; i < 5 && tools.SelectedFacilityId != coreId; i++)
                    { DemoRunClick(root, "facility-next"); foreach (var frame in DemoRunFrames(3)) yield return frame; }
                    Assert.That(tools.SelectedFacilityId, Is.EqualTo(coreId));
                    Assert.That(root.Q("research-settings").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                }
                foreach (var frame in InspectCore()) yield return frame;
                DemoRunClick(root, "facility-upgrade");
                foreach (var frame in DemoRunFrames(5)) yield return frame;
                Assert.That(root.Q<Label>("upgrade-to").text, Is.EqualTo("Lv.2"));
                Assert.That(root.Q<Label>("upgrade-prerequisites").text, Does.Contain("거처와 비축").And.Contain("던전석 Lv.2 업그레이드 연구"));
                string Hints(string name) => string.Join("\n", root.Q(name).Query<Label>().ToList().Select(label => label.text));
                Assert.That(Hints("upgrade-unlocks"), Does.Contain("광맥 추출기"));
                var upgradeRows = root.Q("upgrade-body").Children().ToList();
                for (int rowIndex = 1; rowIndex < upgradeRows.Count; rowIndex++)
                    Assert.That(upgradeRows[rowIndex].worldBound.yMin, Is.GreaterThanOrEqualTo(upgradeRows[rowIndex - 1].worldBound.yMax - 1f),
                        "Overlapping upgrade details at " + upgradeRows[rowIndex].name);
                Assert.That(Hints("upgrade-acquisition-ore"), Does.Contain("굴착").And.Contain("광석 상단").And.Not.Contain("광맥 추출기"));
                Assert.That(root.Q<Label>("upgrade-from").text, Is.EqualTo("Lv.1"));
                Assert.That(root.Q<Button>("upgrade-confirm").enabledInHierarchy, Is.False);
                Assert.That(root.Q("upgrade-warning"), Is.Null);
                SaveDemoGame("demo-run-primitive.png");
                DemoRunClick(root, "upgrade-back");
                host.GetComponent<GridSandboxTools>().DismissFacilityPanel();
                RestoreTrial("first-cut");
                Assert.That(host.World.Facilities.TryGetSnapshot("first-cutter", out var cutter), Is.True);
                host.WorldCamera.orthographicSize = 4.5f;
                host.WorldCamera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(
                    new Vector3(cutter.Cell.X + 1, cutter.Cell.Y + 2, -10));
                foreach (var frame in DemoRunFrames(8)) yield return frame;
                SaveDemoGame("demo-stonecutter.png");
                foreach (var frame in CheckStudyOrders(root)) yield return frame;
                RestoreTrial("before-study");
                foreach (var frame in InspectCore()) yield return frame;
                const string study = "research:core-upgrade-foundation";
                DemoRunClick(root, "facility-upgrade");
                foreach (var frame in DemoRunFrames(5)) yield return frame;
                Assert.That(root.Q<Button>("upgrade-confirm").enabledInHierarchy, Is.False);
                Assert.That(root.Q<Label>("upgrade-prerequisites").text, Does.Contain("Lv.2 업그레이드 연구"));
                Assert.That(Hints("upgrade-acquisition-dressed-stone"), Does.Contain("석재절단기").And.Contain("돌 2"));
                SaveDemoGame("demo-study-required.png");
                DemoRunClick(root, "upgrade-back");
                DemoRunClick(root, "research-open");
                foreach (var frame in DemoRunFrames(5)) yield return frame;
                SelectStudy(root, study);
                Assert.That(root.Q("study-research:core-iron"), Is.Null);
                DemoRunClick(root, "research-add");
                Assert.That(host.World.Research.Queue.Contains(study), Is.True);
                foreach (var frame in DemoRunFrames(5)) yield return frame;
                SaveDemoGame("demo-upgrade-study.png");
                DemoRunClick(root, "research-open");
                RestoreTrial("study-finished");
                foreach (var frame in InspectCore()) yield return frame;
                DemoRunClick(root, "facility-upgrade");
                foreach (var frame in DemoRunFrames(5)) yield return frame;
                Assert.That(root.Q<Button>("upgrade-confirm").enabledInHierarchy, Is.True);
                SaveDemoGame("demo-first-upgrade-ready.png");
                DemoRunClick(root, "upgrade-confirm");
                Assert.That(host.World.Research.Queue.Contains("research:core-iron"), Is.True);
                host.GetComponent<GridSandboxTools>().DismissFacilityPanel();
                RestoreTrial("plates-finished");
                // The trial consumed its exact inputs. A new order should explain both shortages.
                const string workshop = "plate-proof-smith";
                Assert.That(host.World.Facilities.TryGetSnapshot(workshop, out var smith), Is.True);
                var smithRecipe = smith.Definition.ProductionOptions.Single(r => r.Product == "dungeon-stone-plate");
                Assert.That(host.World.Facilities.TryQueueProduction(workshop, smithRecipe.Key, 1), Is.True);
                host.WorldCamera.orthographicSize = 6;
                host.WorldCamera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(
                    new Vector3(smith.Cell.X, smith.Cell.Y + 2.5f, -10));
                foreach (var frame in DemoRunFrames(6)) yield return frame;
                var workPoint = host.Coordinates.CellToWorld.MultiplyPoint3x4(
                    new Vector3(smith.Cell.X + .5f, smith.Cell.Y + .5f, 0));
                Assert.That(host.Selection.TrySelect(workPoint), Is.True);
                tools.SendMessage("Apply", host.Selection.SelectedCell.Value, SendMessageOptions.RequireReceiver);
                foreach (var frame in DemoRunFrames(6)) yield return frame;
                for (int i = 0; i < 5 && tools.SelectedFacilityId != workshop; i++)
                { DemoRunClick(root, "facility-next"); foreach (var frame in DemoRunFrames(3)) yield return frame; }
                Assert.That(tools.SelectedFacilityId, Is.EqualTo(workshop));
                DemoRunClick(root, "facility-tab-production");
                foreach (var frame in DemoRunFrames(4)) yield return frame;
                Assert.That(root.Q("facility-page-production").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(root.Q("production-settings").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(root.Q<Label>("production-readiness").text, Does.Contain("철괴").And.Contain("다듬은 석재").And.Contain("부족"));
                SaveDemoGame("demo-production-blocked.png");
                host.GetComponent<GridSandboxTools>().DismissFacilityPanel();
                RestoreTrial("plates-finished");
                foreach (var frame in InspectCore()) yield return frame;
                string project = host.World.DemoCompletionProjectId;
                DemoRunClick(root, "research-open");
                foreach (var frame in DemoRunFrames(5)) yield return frame;
                CheckStudyCatalog(root);
                Assert.That(root.Q("study-" + project), Is.Null);
                DemoRunClick(root, "research-open");
                foreach (var frame in InspectCore()) yield return frame;
                var tile = root.Q<Button>("facility-upgrade");
                var demolish = root.Q<Button>("facility-remove");
                Assert.That(tile.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(demolish.parent, Is.SameAs(tile.parent));
                Assert.That(demolish.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(tile.worldBound.width, Is.Positive);
                Assert.That(demolish.enabledInHierarchy, Is.False);
                SaveDemoGame("demo-run-iron.png");
                host.SetSimulationSpeed(3);
                DemoRunClick(root, "facility-upgrade");
                Assert.That(host.SimulationSpeed, Is.Zero);
                foreach (var frame in DemoRunFrames(5)) yield return frame;
                Assert.That(root.Q<Label>("upgrade-warning").text, Does.Contain("데모"));
                Assert.That(root.Q<Label>("core-level").text, Is.EqualTo("던전석 Lv.2"));
                Assert.That(root.Q<Label>("upgrade-from").text, Is.EqualTo("Lv.2"));
                Assert.That(root.Q<Label>("upgrade-to").text, Is.EqualTo("Lv.3"));
                Assert.That(Hints("upgrade-acquisition-dungeon-stone-plate"), Does.Contain("대장장이 작업대").And.Contain("보강판"));
                SaveDemoGame("demo-run-upgrade.png");
                DemoRunClick(root, "upgrade-back");
                Assert.That(host.SimulationSpeed, Is.EqualTo(3));
                host.SetSimulationSpeed(0);
                Assert.That(host.World.Research.Queue.Contains(project), Is.False);
                DemoRunClick(root, "facility-upgrade");
                DemoRunClick(root, "upgrade-confirm");
                Assert.That(host.World.Research.Queue.Contains(project), Is.True);
                DemoRunClick(root, "research-open");
                foreach (var frame in DemoRunFrames(5)) yield return frame;
                Assert.That(root.Q("queued-" + project), Is.Null);
                DemoRunClick(root, "research-open");
                foreach (var frame in InspectCore()) yield return frame;
                DemoRunClick(root, "facility-upgrade");
                Assert.That(root.Q<Button>("upgrade-confirm").text, Does.Contain("취소"));
                DemoRunClick(root, "upgrade-confirm");
                Assert.That(host.World.Research.Queue.Contains(project), Is.False);
                RestoreTrial("plates-carried");
                foreach (var frame in DemoRunFrames(4)) yield return frame;
                SaveDemoGame("demo-run-hauling.png");
                host.SetSimulationSpeed(4);
                double haulStart = host.World.Facilities.SimulatedSeconds;
                for (int frame = 1; frame <= 4; frame++)
                {
                    while (host.World.Facilities.SimulatedSeconds < haulStart + frame) yield return null;
                    SaveDemoGame("demo-run-hauling-" + frame + ".png");
                }
                host.SetSimulationSpeed(0);
                RestoreTrial("finish-ready");
                host.SetSimulationSpeed(4);
                double deadline = EditorApplication.timeSinceStartup + 30;
                while (!host.World.DemoEnded)
                { Assert.That(EditorApplication.timeSinceStartup, Is.LessThan(deadline)); yield return null; }
                while (root.Q("ending-choices")?.Q<Button>("demo-return-unsaved")?.enabledInHierarchy != true)
                { Assert.That(EditorApplication.timeSinceStartup, Is.LessThan(deadline), "Victory choices must finish fading in."); yield return null; }
                foreach (var frame in DemoRunFrames(8)) yield return frame;
                Assert.That(host.World.DemoWon, Is.True);
                Assert.That(root.Q<Label>("demo-result").text, Does.Contain("데모 완주"));
                Assert.That(root.Q<Label>("ending-summary").text, Does.Contain("던전석 Lv.3"));
                Assert.That(root.Q("demo-card"), Is.Null);
                Assert.That(root.Q("demo-dialog"), Is.Null);
                Assert.That(root.Q("core-fracture"), Is.Null);
                Assert.That(host.SimulationSpeed, Is.Zero);
                SaveDemoGame("demo-run-victory.png");
                ReleaseDemoCapture(); DemoRunClick(root, "demo-return-unsaved");
                foreach (var frame in DemoRunScene("DemoTitle")) yield return frame;
                byte[] damaged = System.Text.Encoding.UTF8.GetBytes("invalid-isolated-demo-original");
                File.WriteAllBytes(scope.Files.Original, damaged);
                root = Object.FindFirstObjectByType<DemoStartFlow>().GetComponent<UIDocument>().rootVisualElement;
                DemoRunClick(root, "continue-game"); DemoRunClick(root, "demo-load-original");
                foreach (var frame in DemoRunScene("Demo")) yield return frame;
                host = Object.FindFirstObjectByType<GridWorldBehaviour>(); root = host.GetComponent<UIDocument>().rootVisualElement;
                BindDemoCapture(host.GetComponent<UIDocument>(), 1280, 720);
                Assert.That(root.Q<Button>("demo-return-title"), Is.Null);
                Assert.That(host.SimulationSpeed, Is.Zero);
                foreach (var frame in DemoRunFrames(8)) yield return frame;
                SaveDemoUi("demo-run-damaged-original.png");
                ReleaseDemoCapture(); DemoRunClick(root, "demo-return-unsaved");
                foreach (var frame in DemoRunScene("DemoTitle")) yield return frame;
                CollectionAssert.AreEqual(damaged, File.ReadAllBytes(scope.Files.Original), "A failed original load preserves every source byte.");
                CollectionAssert.AreEqual(endedSave, File.ReadAllBytes(scope.Files.Current), "A failed original load must not replace the separate demo slot.");
            }
            finally { ReleaseDemoCapture(); }
        }
    }
}
