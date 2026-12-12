using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using DungeonStory.World.Content;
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
        private const string DiningProofKey = "DungeonStory.DiningCulturePlay";
        private const string DiningResident = "풍습을 배운 주민";
        private const string DiningPrison = "dining-prison", DiningTable = "dining-decoration";
        private const string DiningBench = "dining-bench", DiningMealTable = "dining-meals";
        private const string DiningFood = "survival:preserved_food";
        private static IEnumerator diningProof;

        // Isolated launcher Play entry. Evidence is written next to this run's Unity log.
        public static void RequestDiningCulturePlay()
        {
            RequireBatch();
            DiningCultureAssetSetup.Ensure();
            SessionState.SetBool(ActiveKey, false);
            SessionState.SetBool(DiningProofKey, true);
            SessionState.SetFloat(DiningProofKey + ".start", (float)EditorApplication.timeSinceStartup);
            EditorSceneManager.OpenScene(ScenePath);
            EditorApplication.isPlaying = true;
        }

        [InitializeOnLoadMethod]
        private static void InstallDiningProofObserver()
        { EditorApplication.update -= ObserveDiningProof; EditorApplication.update += ObserveDiningProof; }

        private static void ObserveDiningProof()
        {
            if (!SessionState.GetBool(DiningProofKey, false)) return;
            try
            {
                if (EditorApplication.timeSinceStartup - SessionState.GetFloat(DiningProofKey + ".start", 0) > 120)
                    throw new TimeoutException("Dining culture Play proof exceeded its isolated execution window.");
                if (!EditorApplication.isPlaying) return;
                if (diningProof == null)
                {
                    host = SceneManager.GetActiveScene().GetRootGameObjects().Select(value => value.GetComponent<GridWorldBehaviour>()).Single(value => value != null);
                    if (host.World == null) return;
                    diningProof = CaptureDiningCultureProof();
                }
                if (diningProof.MoveNext()) return;
                SessionState.SetBool(DiningProofKey, false);
                (diningProof as IDisposable)?.Dispose(); diningProof = null;
                Finish(true, "DINING_CULTURE_PLAY=PASS actual furnishing quest, learned resident meal, prisoner stock reservation/cancel, real walking customers, mid-meal JSON continuation and once-only favor/mood/journals.");
            }
            catch (Exception failure)
            {
                SessionState.SetBool(DiningProofKey, false);
                (diningProof as IDisposable)?.Dispose(); diningProof = null;
                File.WriteAllText(EvidencePath("dining-culture-play.txt"), "FAIL\n" + failure);
                Debug.LogException(failure); Finish(false, failure.ToString());
            }
        }

        private static GridWorld CreateDiningCultureWorld()
        {
            string folder = QuestTrapContentAuthoring.Root + "/";
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(folder + "WorldCatalog.asset"));
            var routine = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(folder + "Daily resident routine.asset"));
            try
            {
                // Only initial fixture conditions change. All subsequent hunger/intake is owned by Residents.
                using (var data = new SerializedObject(routine))
                {
                    var needs = data.FindProperty("needs");
                    for (int i = 0; i < needs.arraySize; i++)
                    {
                        var row = needs.GetArrayElementAtIndex(i);
                        using var definition = new SerializedObject(row.FindPropertyRelative("definition").objectReferenceValue);
                        row.FindPropertyRelative("initialSatisfaction").floatValue = definition.FindProperty("id").stringValue == "need:hunger" ? .3f : 1;
                        row.FindPropertyRelative("perSecond").floatValue = 0;
                        row.FindPropertyRelative("workPerSecond").floatValue = 0;
                    }
                    data.FindProperty("workSeconds").floatValue = 120;
                    data.FindProperty("freeSeconds").floatValue = 0;
                    data.FindProperty("startingTraitGroups").ClearArray();
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(catalog))
                { data.FindProperty("residentRoutine").objectReferenceValue = routine; data.ApplyModifiedPropertiesWithoutUndo(); }
                var world = catalog.CreateWorld(32, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
                var boundaries = new List<BoundaryEdit>
                {
                    new(new BoundaryCoord(0, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)),
                    new(new BoundaryCoord(32, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall))
                };
                for (int x = 0; x < 32; x++)
                {
                    boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                    boundaries.Add(new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
                }
                Assert.That(world.TryChangeBoundaries(boundaries, out _, out _), Is.True);
                foreach (var entry in new[] {
                    (DiningBench, QuestTrapContentAuthoring.Bench, 5), (DiningTable, QuestTrapContentAuthoring.Table, 9),
                    (DiningMealTable, "table", 12), (DiningPrison, "prison-workshop", 20),
                    ("dining-shelf", "shop-shelf", 26), ("dining-checkout", "shop-checkout", 28) })
                    Assert.That(world.Facilities.TryPlaceForSetup(entry.Item1, entry.Item2, new CellCoord(entry.Item3, 0), 0, out var reason), Is.True, reason);
                Assert.That(world.Construction.Workforce.TryAdd(DiningResident, new CellCoord(4, 0), 4), Is.True);
                Assert.That(world.Residents.TryEnroll(DiningResident), Is.True);
                foreach (string kind in ResidentWorkKinds.Supported)
                    Assert.That(world.Residents.TrySetWorkPriority(DiningResident, kind, kind == ResidentWorkKinds.Hauling ? 1 : 0), Is.True);
                // Decorations are actual fixture stock and still require hauling and attachment installation.
                Assert.That(world.Facilities.TryDepositItem(DiningBench, QuestTrapContentAuthoring.Cloth, 1), Is.True);
                Assert.That(world.Facilities.TryDepositItem(DiningBench, QuestTrapContentAuthoring.Vase, 1), Is.True);
                Assert.That(world.Facilities.TryDepositItem("dining-shelf", "drinking-water", 4), Is.True);
                Assert.That(world.Defense.TryEnter("invader:scout", new CellCoord(20, 0), new CellCoord(5, 0)), Is.True);
                string captive = world.Defense.ReadInvader(0).CharacterId;
                Assert.That(world.TryCaptureInvader(captive, DiningPrison, out var why), Is.True, why);
                Assert.That(world.Bodies.UsesBodyPlan(captive, "body:human"), Is.True, "Observation needs an actual authored human body.");
                return world;
            }
            finally { Object.DestroyImmediate(routine); Object.DestroyImmediate(catalog); }
        }

        private static IEnumerator CaptureDiningCultureProof()
        {
            var world = CreateDiningCultureWorld();
            string captive = world.Captivity.Prisoners.Single().CharacterId;
            host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
            var document = host.GetComponent<UIDocument>(); var root = document.rootVisualElement;
            capturedPanel = document.panelSettings; previousUiTarget = capturedPanel.targetTexture;
            uiTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32);
            Assert.That(uiTarget.Create(), Is.True); capturedPanel.targetTexture = uiTarget;
            var camera = host.WorldCamera; var priorCamera = camera.targetTexture; camera.targetTexture = uiTarget;
            var scaled = new RenderTexture(1280, 720, 0, RenderTextureFormat.ARGB32);
            Assert.That(scaled.Create(), Is.True);
            var pixels = new Texture2D(1280, 720, TextureFormat.RGB24, false);
            var font = AssetDatabase.LoadAssetAtPath<Font>("Assets/Font/Maplestory Light.ttf");
            Label Label(string name, int size)
            {
                var label = new Label { name = name, enableRichText = false, pickingMode = PickingMode.Ignore };
                label.style.position = Position.Absolute; label.style.fontSize = size; label.style.color = Color.white;
                label.style.whiteSpace = WhiteSpace.Normal; label.style.backgroundColor = new Color(.025f, .045f, .065f, .96f);
                label.style.paddingLeft = 12; label.style.paddingRight = 12; label.style.paddingTop = 6; label.style.paddingBottom = 6;
                label.style.unityFontDefinition = FontDefinition.FromFont(font); root.Add(label); return label;
            }
            var summary = Label("dining-culture-summary", 23);
            summary.style.left = 18; summary.style.right = 18; summary.style.top = 18;
            var journal = Label("dining-culture-journal", 21);
            journal.style.left = 18; journal.style.right = 18; journal.style.bottom = 18;
            var labels = new Dictionary<string, Label>();
            var observerIds = new List<string>();
            var checks = new List<string>();
            var trace = new List<string> { "frame\tunity_frame\trealtime\tgame_seconds\tstage\tcaptive_eating\tmeal_serial\tmeal_elapsed\tstock\tavailable\tobserver1_x\tobserver1_y\tobserver1_elapsed\tobserver1_favor\tobserver2_x\tobserver2_y\tobserver2_elapsed\tobserver2_favor" };
            string folder = EvidencePath("dining-culture-film"); Directory.CreateDirectory(folder);
            string stage = "그림책 의뢰 · 실물 식탁보와 꽃병 운반";
            int frame = 0; double started = Time.realtimeSinceStartupAsDouble, due = started;
            int Count(string actor, string fragment) => world.Residents.GetRecentActivity(actor).Where(row => row.Description.Contains(fragment)).Sum(row => row.Count);
            int Stock() { Assert.That(world.Facilities.TryGetSnapshot(DiningPrison, out var prison), Is.True); return prison.Inventory.Count(DiningFood); }
            int Available() { world.Facilities.TryGetSnapshot(DiningPrison, out var prison); return prison.Inventory.Available(DiningFood); }
            QuestView Quest(string definition) => world.Quests.ReadAll().Single(row => row.DefinitionKey == definition);
            void ActorLabel(string actor, string text, float x, float y, int lane)
            {
                if (!labels.TryGetValue(actor, out var label)) labels.Add(actor, label = Label("dining-actor-" + labels.Count, 20));
                label.text = text;
                var point = camera.WorldToViewportPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x + .5f, y + 1f)));
                label.style.display = point.x < 0 || point.x > 1 ? DisplayStyle.None : DisplayStyle.Flex;
                label.style.left = Mathf.Clamp(point.x * root.layout.width - 80, 12, root.layout.width - 310);
                label.style.top = (1 - point.y) * root.layout.height - 50 - lane * 48;
                label.style.width = 290; label.BringToFront();
            }
            void Film()
            {
                double now = Time.realtimeSinceStartupAsDouble;
                world.Captivity.TryRead(captive, out var held);
                summary.text = "식사 풍습 · 실제 1배속 · 목표 20fps 연속 기록\n" + stage + "\n" + string.Join(" · ", checks.TakeLast(3)); summary.BringToFront();
                var details = new List<string>();
                if (world.Construction.Workforce.TryReadWorker(DiningResident, out var resident))
                {
                    world.Residents.TryRead(DiningResident, out var activity);
                    string action = world.Customs.TryReadPractice(DiningResident, out var practice) ? practice.Label + $" {practice.Elapsed:F1}/{practice.Duration:F1}초" : activity.Action;
                    ActorLabel(DiningResident, "주민 · " + action, resident.Cell.X, resident.Cell.Y, 0);
                }
                ActorLabel(captive, "인간 포로 · " + (held.IsEating ? $"식사 {held.MealElapsed:F1}/{held.MealDuration:F1}초" : "수감 중"), held.X, held.Y, 0);
                var observerValues = new List<string>();
                for (int i = 0; i < observerIds.Count; i++)
                {
                    string id = observerIds[i]; var shopper = world.Shops.Customers.SingleOrDefault(value => value.CharacterId == id);
                    double elapsed = world.Customs.TryReadObservation(id, out var observation) ? observation.Elapsed : 0;
                    double favor = world.Patrons.TryRead(id, out var patron) ? patron.Favor : 0;
                    ActorLabel(id, "손님 " + (i + 1) + " · " + (shopper.ExperienceId != null ? $"관람 {elapsed:F1}초" : shopper.Phase.ToString()), shopper.Cell.X, shopper.Cell.Y, i + 1);
                    observerValues.Add(FormattableString.Invariant($"{shopper.Cell.X}\t{shopper.Cell.Y}\t{elapsed:F6}\t{favor:F6}"));
                    details.Add("손님 " + (i + 1) + $" 호감 {favor:F1} · " + string.Join(" / ", world.Residents.GetRecentActivity(id).Where(value => value.Description.Contains("직접 보니")).Take(1).Select(value => value.Description)));
                }
                details.Add("주민 기록 · " + string.Join(" / ", world.Residents.GetRecentActivity(DiningResident).Where(value => value.Description.Contains("풍습을 따라 했다")).Take(1).Select(value => value.Description)));
                details.Add("포로 기록 · " + string.Join(" / ", world.Residents.GetRecentActivity(captive).Where(value => value.Description.Contains("시선")).Take(1).Select(value => value.Description)));
                journal.text = string.Join("\n", details); journal.BringToFront();
                if (now < due) return;
                due += .05; if (due < now - .05) due = now + .05;
                var active = RenderTexture.active;
                try
                {
                    RenderTexture.active = uiTarget; GL.Clear(true, true, camera.backgroundColor);
                    RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = uiTarget }); RenderOffscreenPanels();
                    Graphics.Blit(uiTarget, scaled); RenderTexture.active = scaled;
                    pixels.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); pixels.Apply();
                    File.WriteAllBytes(Path.Combine(folder, (++frame).ToString("D4") + ".png"), pixels.EncodeToPNG());
                    while (observerValues.Count < 2) observerValues.Add("\t\t\t");
                    trace.Add(FormattableString.Invariant($"{frame}\t{Time.frameCount}\t{now - started:F6}\t{world.Facilities.SimulatedSeconds:F6}\t{stage}\t{held.IsEating}\t{held.MealSerial}\t{held.MealElapsed:F6}\t{Stock()}\t{Available()}\t{observerValues[0]}\t{observerValues[1]}"));
                }
                finally { RenderTexture.active = active; }
            }
            IEnumerable WaitFor(Func<bool> condition, double seconds, string failure)
            {
                double deadline = Time.realtimeSinceStartupAsDouble + seconds;
                while (!condition() && Time.realtimeSinceStartupAsDouble < deadline) { Film(); yield return null; }
                Assert.That(condition(), Is.True, failure);
            }
            IEnumerable Hold(double seconds)
            { double end = Time.realtimeSinceStartupAsDouble + seconds; while (Time.realtimeSinceStartupAsDouble < end) { Film(); yield return null; } }
            void Shot(string name)
            {
                due = 0; Film();
                File.Copy(Path.Combine(folder, frame.ToString("D4") + ".png"), EvidencePath("dining-culture-" + name + ".png"), true);
            }
            try
            {
                CultivationCamera(2, 30);
                Assert.That(world.TryOfferQuest(QuestTrapContentAuthoring.RoomQuest, DiningResident, new[] {
                    new QuestTargetBinding("target", DiningTable), new QuestTargetBinding("reward-store", DiningBench) }, out var reason), Is.True, reason);
                Assert.That(world.QuestCommands.TryAccept(Quest(QuestTrapContentAuthoring.RoomQuest).InstanceKey, out reason), Is.True, reason);
                Assert.That(world.Facilities.TryRequestAttachment(DiningTable, "cloth", QuestTrapContentAuthoring.Cloth, out reason), Is.True, reason);
                Assert.That(world.Facilities.TryRequestAttachment(DiningTable, "vase", QuestTrapContentAuthoring.Vase, out reason), Is.True, reason);
                host.SetSimulationSpeed(1);
                foreach (var tick in WaitFor(() => Quest(QuestTrapContentAuthoring.RoomQuest).Status == QuestStatus.Claimable, 25, "Actual hauling must install both decorations.")) yield return tick;
                host.SetSimulationSpeed(0);
                Assert.That(world.QuestCommands.TryClaimRewards(Quest(QuestTrapContentAuthoring.RoomQuest).InstanceKey, out reason), Is.True, reason);
                Assert.That(world.Research.HasKnowledge(DiningCultureAssetSetup.KnowledgeId), Is.True);
                checks.Add("✓ 의뢰 보상으로 식사 풍습 습득"); Shot("knowledge");

                stage = "배운 주민이 장식된 방에서 식사 풍습을 따라 하는 중";
                CultivationCamera(6, 16);
                Assert.That(world.Facilities.TryDepositItem(DiningMealTable, "meal", 1), Is.True);
                host.SetSimulationSpeed(1);
                foreach (var tick in WaitFor(() => world.Customs.TryReadPractice(DiningResident, out _), 12, "A real resident meal must start the learned custom.")) yield return tick;
                Shot("resident-practice");
                foreach (var tick in WaitFor(() => Count(DiningResident, "풍습을 따라 했다") == 1, 12, "The actual completed resident meal must record its custom once.")) yield return tick;
                host.SetSimulationSpeed(0);
                Assert.That(world.Residents.TryReadMoodEffectContribution(DiningResident, out double happy), Is.True);
                Assert.That(happy, Is.GreaterThan(.08), "Quest gratitude and actual dining practice both contribute mood.");
                checks.Add("✓ 주민 실제 식사·풍습 기록 1회"); Shot("resident-happy");

                stage = "포로 식량 2개 · 실제 예약 취소와 재개 검증";
                CultivationCamera(16, 25);
                Assert.That(world.Facilities.TryDepositItem(DiningPrison, DiningFood, 2), Is.True);
                host.SetSimulationSpeed(1);
                foreach (var tick in WaitFor(() => world.Captivity.TryRead(captive, out var view) && view.IsEating, 3, "The conscious human captive must reserve actual prison food.")) yield return tick;
                host.SetSimulationSpeed(0);
                Assert.That(Stock(), Is.EqualTo(2)); Assert.That(Available(), Is.EqualTo(1));
                Assert.That(world.Facilities.TryWithdrawItem(DiningPrison, DiningFood, 2), Is.False, "Reserved food cannot be withdrawn.");
                Assert.That(world.Bodies.TryInjure(captive, "brain", 12), Is.True);
                world.Tick(.1, new DungeonStory.World.Environment.EnvironmentStepInputs(20, 70));
                Assert.That(world.Captivity.TryRead(captive, out var cancelled) && !cancelled.IsEating, Is.True);
                Assert.That(Stock(), Is.EqualTo(2)); Assert.That(Available(), Is.EqualTo(2)); Assert.That(Count(captive, "식사를 마쳤다"), Is.Zero);
                Assert.That(world.Bodies.TryTreat(captive, "brain", 12), Is.True);
                checks.Add("✓ 취소 시 식량·완료 기록 보존");
                host.SetSimulationSpeed(1);
                foreach (var tick in WaitFor(() => world.Captivity.TryRead(captive, out var view) && view.IsEating, 3, "Recovered captive must start a new actual meal.")) yield return tick;
                host.SetSimulationSpeed(0);
                Assert.That(world.TryOfferQuest(DiningCultureAssetSetup.ObservationQuestId, DiningResident, DiningPrison, out reason), Is.True, reason);
                Assert.That(world.QuestCommands.TryAccept(Quest(DiningCultureAssetSetup.ObservationQuestId).InstanceKey, out reason), Is.True, reason);
                Assert.That(world.Shops.TryReopen(), Is.True, "The captured raider has left the battlefield; reopen the evacuated shop before admitting visitors.");
                foreach (int entry in new[] { 16, 17 })
                {
                    Assert.That(world.Shops.TryAdmit(new CellCoord(entry, 0), 10, 1), Is.True);
                    observerIds.Add(world.Shops.Customers.Last().CharacterId);
                }
                Assert.That(observerIds.Distinct().Count(), Is.EqualTo(2));
                var initialFavor = observerIds.ToDictionary(id => id, id => { Assert.That(world.Patrons.TryRead(id, out var p), Is.True); return p.Favor; });
                stage = "서로 다른 손님 두 명이 인간의 실제 식사 앞으로 걸어와 관람";
                host.SetSimulationSpeed(1);
                foreach (var tick in WaitFor(() => observerIds.All(id => world.Customs.TryReadObservation(id, out var view) && view.Elapsed > .5), 8, "Both actual Shop customers must walk, arrive and watch.")) yield return tick;
                host.SetSimulationSpeed(0); Shot("watching-before-reload");
                Assert.That(world.Shops.Customers.Select(customer => customer.Cell).Distinct().Count(), Is.EqualTo(2), "Watchers need separate actual floor cells.");
                world.Captivity.TryRead(captive, out var priorMeal);
                var beforeObserve = observerIds.ToDictionary(id => id, id => { world.Customs.TryReadObservation(id, out var view); return view.Elapsed; });
                var save = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                File.WriteAllText(EvidencePath("dining-culture-midmeal.json"), JsonUtility.ToJson(save, true));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, world, out var loaded, out reason), Is.True, reason);
                world = loaded; host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
                Assert.That(world.Captivity.TryRead(captive, out var restoredMeal) && restoredMeal.IsEating, Is.True);
                Assert.That(restoredMeal.MealSerial, Is.EqualTo(priorMeal.MealSerial));
                Assert.That(restoredMeal.MealElapsed, Is.EqualTo(priorMeal.MealElapsed));
                Assert.That(restoredMeal.MealItemId, Is.EqualTo(priorMeal.MealItemId));
                Assert.That(Stock(), Is.EqualTo(2)); Assert.That(Available(), Is.EqualTo(1));
                foreach (string id in observerIds)
                {
                    Assert.That(world.Customs.TryReadObservation(id, out var view), Is.True);
                    Assert.That(view.Elapsed, Is.EqualTo(beforeObserve[id]));
                    Assert.That(Count(id, "직접 보니 흥미로웠다"), Is.Zero);
                }
                checks.Add("✓ 식사·관람 중 JSON 복원");
                stage = "복원된 같은 식사와 관람을 1배속으로 계속 진행";
                host.SetSimulationSpeed(1);
                foreach (var tick in WaitFor(() => Count(captive, "식사를 마쳤다") == 1, 22, "Only consumed food may finish the meal and observation.")) yield return tick;
                foreach (var tick in Hold(.25)) yield return tick;
                host.SetSimulationSpeed(0);
                Assert.That(Stock(), Is.EqualTo(1)); Assert.That(Available(), Is.EqualTo(1));
                foreach (string id in observerIds)
                {
                    Assert.That(world.Patrons.TryRead(id, out var patron), Is.True);
                    Assert.That(patron.Favor, Is.EqualTo(initialFavor[id] + 1));
                    Assert.That(Count(id, "직접 보니 흥미로웠다"), Is.EqualTo(1));
                }
                Assert.That(Count(captive, "마음이 불편했다"), Is.EqualTo(1));
                Assert.That(world.Residents.TryReadMoodEffectContribution(captive, out double distress), Is.True);
                Assert.That(distress, Is.LessThan(0));
                Assert.That(Quest(DiningCultureAssetSetup.ObservationQuestId).Status, Is.EqualTo(QuestStatus.Claimable));
                checks.Add("✓ 손님 호감 +1·개인 기록 각 1회"); checks.Add("✓ 포로 기분 저하·기록 1회");
                stage = "완료 · 실제 소비 1개 · 관람 의뢰 달성 · 중립적 개인 기록";
                foreach (var tick in Hold(1.2)) yield return tick;
                Shot("completed");
                var final = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(final, world, out loaded, out reason), Is.True, reason);
                foreach (string id in observerIds)
                    Assert.That(loaded.Residents.GetRecentActivity(id).Where(row => row.Description.Contains("직접 보니 흥미로웠다")).Sum(row => row.Count), Is.EqualTo(1));
                File.WriteAllText(EvidencePath("dining-culture-final.json"), JsonUtility.ToJson(final, true));
                File.WriteAllText(EvidencePath("dining-culture-play.txt"), "PASS\n" + string.Join("\n", checks) + "\nActual simulation speed 1; capture target interval 0.05s. frames.tsv preserves actual wall/game timing; encode at matching 20fps or use actual frame durations. No generated/repeated frames.\n");
            }
            finally
            {
                host.SetSimulationSpeed(0); camera.targetTexture = priorCamera;
                summary.RemoveFromHierarchy(); journal.RemoveFromHierarchy(); foreach (var label in labels.Values) label.RemoveFromHierarchy();
                File.WriteAllLines(Path.Combine(folder, "frames.tsv"), trace);
                Object.DestroyImmediate(pixels); scaled.Release(); Object.DestroyImmediate(scaled);
            }
        }
    }
}
