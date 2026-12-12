using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Presentation;
using DungeonStory.World.Quests;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private const string QuestProofSession = "DungeonStory.QuestPlayProof";
        private const string QuestProofActor = "quest:artisan";
        private static IEnumerator questProof;
        public static void RequestQuestPlay()
        {
            RequireBatch(); QuestTrapContentAuthoring.EnsureContent(); SessionState.SetBool(ActiveKey, false);
            SessionState.SetBool(QuestProofSession, true);
            SessionState.SetFloat(QuestProofSession + ".start", (float)EditorApplication.timeSinceStartup);
            EditorSceneManager.OpenScene(ScenePath); EditorApplication.isPlaying = true;
        }
        [InitializeOnLoadMethod]
        private static void InstallQuestProofObserver()
        { EditorApplication.update -= ObserveQuestProof; EditorApplication.update += ObserveQuestProof; }
        private static void ObserveQuestProof()
        {
            if (!SessionState.GetBool(QuestProofSession, false)) return;
            try
            {
                if (error != null) throw new InvalidOperationException(error);
                if (EditorApplication.timeSinceStartup - SessionState.GetFloat(QuestProofSession + ".start", 0) > 115)
                    throw new TimeoutException("Quest room proof did not complete in its isolated Play window.");
                if (!EditorApplication.isPlaying) return;
                if (questProof == null)
                {
                    host = SceneManager.GetActiveScene().GetRootGameObjects().Select(value => value.GetComponent<GridWorldBehaviour>()).Single(value => value != null);
                    if (host.World == null) return;
                    questProof = CaptureQuestRoomProof();
                }
                if (questProof.MoveNext()) return;
                SessionState.SetBool(QuestProofSession, false); (questProof as IDisposable)?.Dispose(); questProof = null;
                Finish(true, "Quest/room proof: actual UI accept/claim, resident production and hauling, physical attachment custody, partial JSON continuation, current-room walls and rewards.");
            }
            catch (Exception failure)
            {
                SessionState.SetBool(QuestProofSession, false); (questProof as IDisposable)?.Dispose(); questProof = null;
                Debug.LogException(failure); Finish(false, failure.ToString());
            }
        }
        private static GridWorld CreateQuestProofWorld()
        {
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(QuestTrapContentAuthoring.Root + "/WorldCatalog.asset"));
            var routine = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(QuestTrapContentAuthoring.Root + "/Daily resident routine.asset"));
            try
            {
                using (var data = new SerializedObject(routine))
                {
                    data.FindProperty("workSeconds").floatValue = 120; data.FindProperty("freeSeconds").floatValue = 0;
                    var needs = data.FindProperty("needs");
                    for (int i = 0; i < needs.arraySize; i++)
                    {
                        var row = needs.GetArrayElementAtIndex(i);
                        row.FindPropertyRelative("initialSatisfaction").floatValue = row.FindPropertyRelative("maximum").floatValue;
                        row.FindPropertyRelative("perSecond").floatValue = 0; row.FindPropertyRelative("workPerSecond").floatValue = 0;
                    }
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(catalog))
                { data.FindProperty("residentRoutine").objectReferenceValue = routine; data.ApplyModifiedPropertiesWithoutUndo(); }
                var world = catalog.CreateWorld(24, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
                var edges = new List<BoundaryEdit>();
                foreach (int x in new[] { 0, 24 }) edges.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
                edges.Add(new BoundaryEdit(new BoundaryCoord(16, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.OpenDoor)));
                for (int x = 0; x < 24; x++)
                {
                    edges.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                    edges.Add(new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
                }
                Assert.That(world.TryChangeBoundaries(edges, out _, out _), Is.True);
                foreach (var entry in new[] { ("quest-bench", QuestTrapContentAuthoring.Bench, 6), ("quest-table", QuestTrapContentAuthoring.Table, 10), ("other-table", QuestTrapContentAuthoring.Table, 18) })
                    Assert.That(world.Facilities.TryPlaceForSetup(entry.Item1, entry.Item2, new CellCoord(entry.Item3, 0), 0, out var reason), Is.True, reason);
                Assert.That(world.Construction.Workforce.TryAdd(QuestProofActor, new CellCoord(4, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(QuestProofActor), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(QuestProofActor, ResidentWorkKinds.Production, 1), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(QuestProofActor, ResidentWorkKinds.Hauling, 2), Is.True);
                // Only raw materials are fixture stock. All cloth/vases are created by actual resident recipes.
                Assert.That(world.Facilities.TryDepositItem("quest-bench", "stone", 6), Is.True);
                Assert.That(world.Facilities.TryDepositItem("quest-bench", "wood", 2), Is.True);
                return world;
            }
            finally { Object.DestroyImmediate(routine); Object.DestroyImmediate(catalog); }
        }
        private static IEnumerator CaptureQuestRoomProof()
        {
            var world = CreateQuestProofWorld(); host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
            var document = host.GetComponent<UIDocument>(); var root = document.rootVisualElement;
            capturedPanel = document.panelSettings; previousUiTarget = capturedPanel.targetTexture;
            uiTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32); Assert.That(uiTarget.Create(), Is.True);
            capturedPanel.targetTexture = uiTarget;
            var camera = host.WorldCamera; var priorCamera = camera.targetTexture; camera.targetTexture = uiTarget;
            CultivationCamera(1, 22);
            var scaled = new RenderTexture(1280, 720, 0, RenderTextureFormat.ARGB32); Assert.That(scaled.Create(), Is.True);
            var pixels = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            var overlay = new Label { name = "quest-room-proof", enableRichText = false, pickingMode = PickingMode.Ignore };
            overlay.style.position = Position.Absolute; overlay.style.left = 18; overlay.style.bottom = 18; overlay.style.width = 1900;
            overlay.style.fontSize = 22; overlay.style.whiteSpace = WhiteSpace.Normal; overlay.style.color = Color.white;
            overlay.style.backgroundColor = new Color(.025f, .06f, .08f, .95f); overlay.style.paddingLeft = 14; overlay.style.paddingTop = 10;
            overlay.style.unityFontDefinition = FontDefinition.FromFont(AssetDatabase.LoadAssetAtPath<Font>("Assets/Font/Maplestory Light.ttf")); root.Add(overlay);
            string folder = EvidencePath("quest-room-film"); Directory.CreateDirectory(folder);
            var trace = new List<string> { "frame\tunity_frame\trealtime\tworld_seconds\tstage\tproduced\tcloth_applied\tvase_applied" };
            var checks = new List<string>(); int frame = 0; string stage = "의뢰 수락 전";
            double started = Time.realtimeSinceStartupAsDouble, due = started;
            void Click(string name)
            {
                var button = root.Q<Button>(name); Assert.That(button, Is.Not.Null, "Missing actual UI control: " + name);
                Assert.That(button.enabledInHierarchy, Is.True, name); Assert.That(button.worldBound.width, Is.GreaterThan(0), name);
                using var submit = NavigationSubmitEvent.GetPooled(); submit.target = button; button.SendEvent(submit);
            }
            QuestView Quest(string definition) => world.Quests.ReadAll().Single(value => value.DefinitionKey == definition);
            string Applied(string facility, string slot) => world.Facilities.ReadAttachments(facility).FirstOrDefault(value => value.SlotId == slot).AppliedItem;
            void Film()
            {
                double now = Time.realtimeSinceStartupAsDouble;
                overlay.text = "식당 꾸미기 · 실제 1배속 · 목표 20fps 연속 기록\n" + stage + "\n" + string.Join(" · ", checks.TakeLast(3)); overlay.BringToFront();
                if (now < due) return; due += .05; if (due < now - .05) due = now + .05;
                var active = RenderTexture.active;
                try
                {
                    RenderTexture.active = uiTarget; GL.Clear(true, true, camera.backgroundColor);
                    RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = uiTarget }); RenderOffscreenPanels();
                    Graphics.Blit(uiTarget, scaled); RenderTexture.active = scaled; pixels.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); pixels.Apply();
                    File.WriteAllBytes(Path.Combine(folder, (++frame).ToString("D4") + ".png"), pixels.EncodeToPNG());
                    var production = world.Quests.ReadAll().FirstOrDefault(value => value.DefinitionKey == QuestTrapContentAuthoring.ProductionQuest);
                    double produced = production?.Objectives.FirstOrDefault()?.Progress ?? 0;
                    trace.Add(FormattableString.Invariant($"{frame}\t{Time.frameCount}\t{now - started:F6}\t{world.Facilities.SimulatedSeconds:F6}\t{stage}\t{produced}\t{Applied("quest-table", "cloth")}\t{Applied("quest-table", "vase")}"));
                }
                finally { RenderTexture.active = active; }
            }
            IEnumerable Wait(double seconds)
            { double until = Time.realtimeSinceStartupAsDouble + seconds; while (Time.realtimeSinceStartupAsDouble < until) { Film(); yield return null; } }
            void OpenQuests()
            {
                var control = root.Q<Button>("quests-open") ?? root.Q<Button>("quest-open") ?? root.Q<Button>("quest-toggle");
                Assert.That(control, Is.Not.Null, "Quest HUD entry button must exist.");
                if (root.Q("quest-panel") == null || root.Q("quest-panel").resolvedStyle.display == DisplayStyle.None) Click(control.name);
            }
            IEnumerable Inspect(int x)
            {
                if (!root.Q("toolbar").ClassListContains("industry-active")) { SelectTool("facility-panel"); yield return null; }
                Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(new CellCoord(x, 0))), Is.True);
                SelectTool("facility-inspect");
                yield return null;
            }
            void Still(string name) { Film(); CaptureUi("quest-room-" + name + ".png"); }
            try
            {
                foreach (var tick in Wait(.5)) yield return tick;
                Assert.That(world.TryOfferQuest(QuestTrapContentAuthoring.ProductionQuest, QuestProofActor, "quest-bench", out var reason), Is.True, reason);
                OpenQuests(); foreach (var tick in Wait(.4)) yield return tick; Click("quest-accept");
                Assert.That(Quest(QuestTrapContentAuthoring.ProductionQuest).Status, Is.EqualTo(QuestStatus.Active));
                Still("accepted"); Click("quest-close");
                Assert.That(world.Facilities.TryQueueProduction("quest-bench", "table-vase", 6), Is.True);
                Assert.That(world.Facilities.TryQueueProduction("quest-bench", "red-cloth", 1), Is.True);
                host.SetSimulationSpeed(1); stage = "주민이 작업대에서 꽃병 6개와 식탁보 제작";
                bool restored = false; double deadline = Time.realtimeSinceStartupAsDouble + 45;
                while (Time.realtimeSinceStartupAsDouble < deadline)
                {
                    var progress = Quest(QuestTrapContentAuthoring.ProductionQuest).Objectives[0].Progress;
                    if (!restored && progress >= 1 && progress < 6)
                    {
                        host.SetSimulationSpeed(0);
                        var save = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out reason), Is.True, reason);
                        world = loaded; host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(1); restored = true;
                        Assert.That(Quest(QuestTrapContentAuthoring.ProductionQuest).Objectives[0].Progress, Is.EqualTo(progress)); checks.Add("✓ 제작 중 JSON 복원");
                    }
                    if (world.Facilities.TryGetSnapshot("quest-bench", out var bench) && bench.Inventory.Count(QuestTrapContentAuthoring.Cloth) == 1 && progress >= 6) break;
                    Film(); yield return null;
                }
                Assert.That(restored, Is.True); Assert.That(Quest(QuestTrapContentAuthoring.ProductionQuest).Status, Is.EqualTo(QuestStatus.Claimable));
                checks.Add("✓ 실제 제작 6개"); host.SetSimulationSpeed(0); OpenQuests(); foreach (var tick in Wait(.4)) yield return tick;
                Click("quest-claim"); Assert.That(Quest(QuestTrapContentAuthoring.ProductionQuest).Status, Is.EqualTo(QuestStatus.Completed)); Still("production-reward"); Click("quest-close");
                Assert.That(world.TryOfferQuest(QuestTrapContentAuthoring.RoomQuest, QuestProofActor, "quest-table", out reason), Is.True, reason);
                OpenQuests(); foreach (var tick in Wait(.4)) yield return tick;
                Click("quest-instance-" + Quest(QuestTrapContentAuthoring.RoomQuest).InstanceKey); Click("quest-accept"); Click("quest-close");
                Assert.That(world.Residents.TrySetWorkPriority(QuestProofActor, ResidentWorkKinds.Production, 0), Is.True);
                Assert.That(world.Residents.TrySetWorkPriority(QuestProofActor, ResidentWorkKinds.Hauling, 1), Is.True);
                foreach (var tick in Inspect(18)) yield return tick; foreach (var tick in Wait(.4)) yield return tick; Click("furnishing-apply-vase"); host.SetSimulationSpeed(1);
                stage = "다른 방에 실제 꽃병 설치 · 선택한 식당 목표에는 미포함"; deadline = Time.realtimeSinceStartupAsDouble + 20;
                while (Applied("other-table", "vase") == null && Time.realtimeSinceStartupAsDouble < deadline) { Film(); yield return null; }
                Assert.That(Applied("other-table", "vase"), Is.EqualTo(QuestTrapContentAuthoring.Vase));
                Assert.That(Quest(QuestTrapContentAuthoring.RoomQuest).Status, Is.EqualTo(QuestStatus.Active)); checks.Add("✓ 다른 방은 미집계");
                host.SetSimulationSpeed(0); foreach (var tick in Inspect(10)) yield return tick; foreach (var tick in Wait(.4)) yield return tick;
                Click("furnishing-apply-cloth"); Click("furnishing-apply-vase");
                Assert.That(Applied("quest-table", "vase"), Is.Null); checks.Add("✓ 운반 전 미설치");
                host.SetSimulationSpeed(1); stage = "같은 식탁에 주민이 실제 식탁보와 꽃병 운반·설치"; deadline = Time.realtimeSinceStartupAsDouble + 25;
                while ((Applied("quest-table", "cloth") == null || Applied("quest-table", "vase") == null) && Time.realtimeSinceStartupAsDouble < deadline) { Film(); yield return null; }
                Assert.That(Applied("quest-table", "cloth"), Is.EqualTo(QuestTrapContentAuthoring.Cloth)); Assert.That(Applied("quest-table", "vase"), Is.EqualTo(QuestTrapContentAuthoring.Vase));
                foreach (var tick in Wait(.3)) yield return tick;
                Assert.That(Quest(QuestTrapContentAuthoring.RoomQuest).Status, Is.EqualTo(QuestStatus.Claimable)); checks.Add("✓ 같은 식탁·실물 설치"); host.SetSimulationSpeed(0);
                var twoTables = new RoomArrangementRequirements(new[] { new RoomArrangementRequirement("two-tables", 2,
                    definitionId: QuestTrapContentAuthoring.Table, requiredKind: RoomArrangementObjectKind.Facility) });
                Assert.That(world.RoomArrangements.Evaluate("quest-table", twoTables).Satisfied, Is.False);
                var wall = new BoundaryCoord(16, 0, BoundaryAxis.Vertical);
                Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(wall, new CellBoundary(BoundaryKind.Open)) }, out _, out _), Is.True);
                Assert.That(world.RoomArrangements.Evaluate("quest-table", twoTables).Satisfied, Is.True);
                Assert.That(world.TryChangeBoundaries(new[] { new BoundaryEdit(wall, new CellBoundary(BoundaryKind.OpenDoor)) }, out _, out _), Is.True);
                Assert.That(world.RoomArrangements.Evaluate("quest-table", twoTables).Satisfied, Is.False);
                Assert.That(world.Facilities.Snapshots.Sum(value => value.Inventory.Count(QuestTrapContentAuthoring.Vase)), Is.EqualTo(6));
                checks.Add("✓ 벽 병합·분할 후 기준 유지"); OpenQuests(); foreach (var tick in Wait(.4)) yield return tick;
                Click("quest-instance-" + Quest(QuestTrapContentAuthoring.RoomQuest).InstanceKey); Still("checklist");
                Click("quest-claim"); Assert.That(Quest(QuestTrapContentAuthoring.RoomQuest).Status, Is.EqualTo(QuestStatus.Completed));
                Assert.That(Quest(QuestTrapContentAuthoring.RoomQuest).Rewards.All(value => value.Status == QuestRewardStatus.Paid), Is.True);
                checks.Add("✓ 물품·기분 보상 지급"); stage = "완료 · 실제 설치물과 지급 내역 유지"; foreach (var tick in Wait(1)) yield return tick; Still("completed");
                File.WriteAllText(EvidencePath("quest-room-play.txt"), "PASS\n" + string.Join("\n", checks) + "\nTarget capture interval 0.05s; frames.tsv records actual realtime and game time.\n");
                File.WriteAllText(EvidencePath("quest-room-final.json"), JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world), true));
            }
            finally
            {
                host.SetSimulationSpeed(0); camera.targetTexture = priorCamera; overlay.RemoveFromHierarchy();
                File.WriteAllLines(Path.Combine(folder, "frames.tsv"), trace);
                Object.DestroyImmediate(pixels); scaled.Release(); Object.DestroyImmediate(scaled);
            }
        }
    }
}
