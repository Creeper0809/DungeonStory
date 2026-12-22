using System;
using System.Collections;
using System.IO;
using DungeonStory.World.Persistence;
using DungeonStory.World.Runtime;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    public sealed class DemoGameEntry : MonoBehaviour
    {
        [SerializeField] private DemoScenarioSO scenario;
        [SerializeField] private GridWorldBehaviour host;
        internal DemoScenarioSO Scenario => scenario;
        private GridSandboxTools tools;
        private DemoSaveFile files;
        private string loadPath, initial;
        private VisualElement root;
        private Foldout menu;
        private Button restart;
        private DemoDialog dialog;
        private bool ready, leaving;
        private DemoEndingSequence ending;
        private Label researchHint;
        private float hintTime;

        private void Awake()
        {
            if (!scenario || !host) throw new InvalidOperationException("Demo scene configuration is incomplete.");
            if (DemoLaunch.World == null && !DemoLaunch.Continue) { SceneManager.LoadScene(scenario.TitleScene); return; }
            tools = host.GetComponent<GridSandboxTools>();
            if (!string.Equals(DemoLaunch.SavePath, scenario.SavePath, StringComparison.Ordinal))
                throw new InvalidOperationException("Demo scene save slot does not match its launch scenario.");
            files = new DemoSaveFile(scenario.SavePath);
            tools.DemoSession = this;
            tools.UseSaveSlot(files.Current);
            var world = DemoLaunch.World;
            var inputs = DemoLaunch.Inputs;
            if (DemoLaunch.Continue)
            {
                loadPath = DemoLaunch.SelectedSave ?? files.Original;
                // This temporary scene supplies definitions to the checkpoint loader.
                world = scenario.Grid.CreateWorld(null, out inputs, isRestore: true);
                scenario.ConfigureAptitudes(world);
            }
            else if (!world.HasDemoGoal) scenario.ApplyDemoGoal(world);
            host.DemoModalOpen = true;
            host.InitializePreparedWorld(world, inputs);
            host.SetSimulationSpeed(0);
            DemoLaunch.Clear();
        }

        private IEnumerator Start()
        {
            if (tools == null) yield break;
            yield return null; // Bind the mover, environment controls and selection before the first tick.
            root = host.GetComponent<UIDocument>().rootVisualElement;
            menu = root.Q<Foldout>("game-menu");
            var debug = root.Q("debug-tools");
            if (debug != null) debug.style.display = DisplayStyle.None;
            root.AddToClassList("play-hud");
            try
            {
                if (loadPath != null) Load(loadPath);
                else
                {
                    var first = tools.CaptureCheckpoint();
                    first.speed = 1;
                    initial = DemoSaveFile.Freeze(first);
                    host.SetSimulationSpeed(1);
                    FocusSettlement(true);
                    ShowResearchHint();
                }
            }
            catch (Exception error)
            {
                Prompt("던전을 열 수 없습니다", "저장 파일은 그대로 남아 있습니다.\n" + error.Message);
                dialog.Add("demo-return-unsaved", "타이틀로", () => ReturnToTitle(false));
                yield break;
            }
            restart = new Button(AskRestart) { name = "demo-restart", text = "다시 시작" };
            HudIcons.Apply(restart,"restart",true,16);
            menu.Add(restart);
            var goTitle = new Button(AskReturn) { name = "demo-return-title", text = "타이틀로" };
            HudIcons.Apply(goTitle,"exit",true,16);
            menu.Add(goTitle);
            ready = true;
            Resume();
        }

        private void ShowResearchHint()
        {
            if (host.World.Research.Queue.Count != 0) return;
            var tab = root.Q<Button>("research-open");
            // Keep the button's own text for sizing and input. Only the caption moves.
            researchHint = new Label(tab.text) { name = "first-research-hint", pickingMode = PickingMode.Ignore };
            tab.AddToClassList("first-research");
            tab.Add(researchHint);
            tab.clicked += HideResearchHint;
        }

        private void AnimateResearchHint()
        {
            if (host.World.DemoEnded || host.World.Research.Queue.Count != 0 || researchHint.panel == null)
            {
                HideResearchHint();
                return;
            }

            // Two short arcs, then leave the caption still. Pausing the world keeps the UI responsive.
            hintTime = (hintTime + Time.unscaledDeltaTime) % 3f;
            float t = hintTime - .45f;
            if (t < 0 || t > .72f)
            {
                if (researchHint.style.translate.keyword != StyleKeyword.Null)
                    researchHint.style.translate = StyleKeyword.Null;
                return;
            }
            bool second = t >= .42f;
            float phase = second ? (t - .42f) / .30f : t / .42f;
            float lift = (second ? 3.5f : 6f) * 4f * phase * (1f - phase);
            researchHint.style.translate = new Translate(0, -lift, 0);
        }

        private void HideResearchHint()
        {
            if (researchHint == null) return;
            if (researchHint.parent is Button tab)
            {
                tab.clicked -= HideResearchHint;
                tab.RemoveFromClassList("first-research");
                researchHint.RemoveFromHierarchy();
            }
            researchHint = null;
        }

        private void LateUpdate()
        {
            if (!ready || leaving || dialog != null) return;
            if (researchHint != null) AnimateResearchHint();
            if (!host.World.DemoEnded) return;
            if (ending == null)
            {
                host.DemoModalOpen = true;
                menu.value = false;
                restart.name = "demo-restart-menu";
                tools.ShowHomeForEnding();
                ending = new DemoEndingSequence(host, scenario.DemoCoreId, root, initial != null);
                if (initial != null) ending.AddChoice("demo-restart", "다시 시작", Restart);
                else ending.AddChoice("demo-new-story", "새 이야기", () => ReturnToTitle(true));
                ending.AddChoice("demo-load", "저장 불러오기", SelectFile).SetEnabled(DemoDialog.HasSave(files));
                ending.AddChoice("demo-return-unsaved", "타이틀로", () => ReturnToTitle(false));
            }
            // The host stops world ticks while the shot uses Unity's frame clock.
            ending.Advance(Time.deltaTime);
        }

        private void OnDisable()
        {
            HideResearchHint();
            ending?.Dispose();
            ending = null;
        }

        private void Prompt(string title, string message)
        {
            host.DemoModalOpen = true;
            menu.value = false;
            dialog?.Close();
            dialog = new DemoDialog(root, title, message);
        }

        private void Resume()
        {
            dialog?.Close();
            dialog = null;
            if (ending != null && ending.World != host.World)
            {
                ending.Dispose();
                ending = null;
            }
            host.DemoModalOpen = host.World.DemoEnded;
            if (ending != null) ending.RestoreFocus();
            else restart.name = "demo-restart";
        }

        private void AskRestart()
        {
            if (host.GameplayBlocked || leaving) return;
            const string warning = "저장하지 않은 진행이 사라집니다.";
            if (initial == null)
            {
                Prompt("새 이야기", "시작 기록이 없어 같은 조건으로 다시 시작할 수 없습니다.\n" + warning);
                dialog.Add("demo-new-story", "새 이야기", () => ReturnToTitle(true));
            }
            else
            {
                Prompt("다시 시작", "같은 정착지와 주민으로 첫날부터 다시 시작합니다.\n" + warning);
                dialog.Add("demo-restart-confirm", "다시 시작", Restart);
            }
            Cancel();
        }

        private void Restart()
        {
            try
            {
                var commit = tools.PrepareCheckpoint(DemoSaveFile.Thaw(initial), scenario, out var start);
                CheckStart(start);
                commit();
                HideResearchHint();
                FocusSettlement(true);
                Resume();
            }
            catch (Exception error) { Failure("다시 시작할 수 없습니다", error); }
        }

        private void AskReturn()
        {
            if (host.GameplayBlocked || leaving) return;
            Prompt("타이틀로", "저장하지 않고 돌아가면 이번에 진행한 내용이 사라집니다.");
            dialog.Add("demo-save-return", "저장 후 타이틀", () => RequestSave(true));
            dialog.Add("demo-return-unsaved", "저장 없이 타이틀", () => ReturnToTitle(false));
            Cancel();
        }

        private void ReturnToTitle(bool newStory)
        {
            if (leaving) return;
            leaving = true;
            DemoLaunch.NewStory = newStory;
            SceneManager.LoadScene(scenario.TitleScene);
        }

        internal void OpenFileMenu(bool save)
        {
            if (!ready || leaving || host.GameplayBlocked) return;
            if (save) RequestSave(false);
            else SelectFile();
        }

        private void SelectFile()
        {
            Prompt("저장 불러오기", DemoDialog.HasSave(files) ? "불러올 저장을 선택하세요." : "불러올 저장이 없습니다.");
            dialog.ListFiles(files, path =>
            {
                if (host.World.DemoEnded) { TryLoad(path); return; }
                Prompt("저장 불러오기", "저장하지 않은 진행이 사라집니다.");
                dialog.Add("demo-load-confirm", "불러오기", () => TryLoad(path));
                Cancel();
            });
            Cancel();
        }

        private void TryLoad(string path)
        {
            try { Load(path); Resume(); }
            catch (Exception error) { Failure("저장을 불러올 수 없습니다", error); }
        }

        private void Load(string path)
        {
            var current = files.Read(path, out var first);
            var commit = Prepare(current, first, out _);
            commit();
            HideResearchHint();
            initial = first;
            FocusSettlement(false);
            root.Q<Label>("status").text = initial == null
                ? "시작 기록이 없어 같은 조건으로 다시 시작할 수 없습니다." : "저장한 던전을 불러왔습니다.";
        }

        private static void CheckStart(GridWorld start)
        {
            if (start.DemoEnded || start.Research.CurrentStage?.Previous != null)
                throw new InvalidDataException("시작 기록의 던전석 레벨이나 상태가 올바르지 않습니다.");
        }

        private Action Prepare(GridSandboxSaveData current, string first, out GridWorld candidate)
        {
            if (first != null)
            {
                var start = DemoSaveFile.Thaw(first);
                var a = start.world.campaign?.region;
                var b = current.world.campaign?.region;
                if (a == null || b == null || a.Seed != b.Seed || a.HomeQ != b.HomeQ || a.HomeR != b.HomeR ||
                    start.world.width != current.world.width || start.world.height != current.world.height ||
                    start.world.calendar?.elapsedSeconds != 0)
                    throw new InvalidDataException("시작 기록과 현재 던전의 지도 또는 정착지가 일치하지 않습니다.");
                tools.PrepareCheckpoint(start, scenario, out var beginning);
                CheckStart(beginning);
            }
            return tools.PrepareCheckpoint(current, scenario, out candidate);
        }

        private void RequestSave(bool returnAfter)
        {
            if (!File.Exists(files.Current)) { Save(false, returnAfter); return; }
            try
            {
                var data = files.Read(files.Current, out var first);
                Prepare(data, first, out var old);
                Prompt("데모 저장 교체", $"{File.GetLastWriteTime(files.Current):yyyy.MM.dd  HH:mm}    ·    {old.Calendar.Minute / 1440 + 1}일차    ·    {old.Research.CurrentStage.Label}\n\n이 저장을 백업으로 옮기고 현재 진행을 저장합니다.\n이전 백업은 교체됩니다.");
                dialog.Add("demo-overwrite", returnAfter ? "교체하고 타이틀로" : "교체하기", () => Save(true, returnAfter));
                Cancel();
            }
            catch (Exception error)
            {
                Prompt("데모 저장을 읽을 수 없습니다", error.Message +
                    "\n\n읽을 수 없는 파일은 별도로 보관하고 현재 진행을 새로 저장합니다. 직전 백업과 기존 저장은 유지됩니다.");
                dialog.Add("demo-preserve-save", returnAfter ? "따로 보관하고 저장 후 타이틀" : "따로 보관하고 저장", () => Save(true, returnAfter, true));
                Cancel();
            }
        }

        private void Save(bool replace, bool returnAfter, bool preserve = false)
        {
            if (leaving || host.World.DemoEnded) return;
            try
            {
                void Validate(GridSandboxSaveData data, string first) => Prepare(data, first, out _);
                var current = tools.CaptureCheckpoint();
                if (preserve) files.SavePreservingUnreadable(current, initial, Validate);
                else files.Save(current, initial, replace, Validate);
                if (returnAfter) ReturnToTitle(false);
                else { Resume(); root.Q<Label>("status").text = "던전을 저장했습니다."; }
            }
            catch (Exception error) { Failure("저장할 수 없습니다", error); }
        }

        private void Failure(string title, Exception error)
        {
            Prompt(title, "현재 진행과 저장 파일은 그대로 유지됩니다.\n" + error.Message);
            dialog.Add("demo-cancel", "확인", Resume);
        }

        private void Cancel() => dialog.Add("demo-cancel", "취소", Resume);

        private void FocusSettlement(bool firstDay)
        {
            var workers = host.World.Construction.Workforce.WorkerSnapshots;
            float focusY = workers.Count > 0 ? workers[0].Cell.Y : 0;
            float focusX = host.World.Grid.Width * .5f;
            float size = focusX / host.WorldCamera.aspect + 1;
            if (firstDay && workers.Count > 0)
            {
                int left = workers[0].Cell.X, right = left;
                foreach (var worker in workers)
                {
                    left = Mathf.Min(left, worker.Cell.X);
                    right = Mathf.Max(right, worker.Cell.X);
                }
                focusX = (left + right + 1) * .5f;
                size = Mathf.Max(5, (right - left + 9) * .5f / host.WorldCamera.aspect);
                if (scenario.GuaranteeStartingLandmarks)
                {
                    focusX = host.World.Grid.Width * .5f;
                    // Frame both visible landmarks even when the entrance is
                    // beyond the water. Unseen underground cells never steer the view.
                    float minX = focusX - 10, maxX = focusX + 10;
                    void Include(float x)
                    {
                        minX = Mathf.Min(minX, x - 4);
                        maxX = Mathf.Max(maxX, x + 4);
                    }
                    float shore = float.PositiveInfinity;
                    if (host.World.Liquids != null)
                        foreach (var water in host.World.Liquids.OccupiedCells)
                        {
                            float offset = water.X + .5f - focusX;
                            if (Mathf.Abs(offset) < Mathf.Abs(shore) &&
                                host.World.Grid.TryGetCell(water, out var cell) && cell.Area == Spatial.CellArea.Exterior &&
                                LocalExplorationVisibility.CanInspect(host.World, water))
                                shore = offset;
                        }
                    if (float.IsFinite(shore)) Include(focusX + shore);
                    for (int i = 0; i < host.World.Grid.Width; i++)
                    {
                        int x = (int)focusX + (i % 2 == 0 ? i / 2 : -(i + 1) / 2);
                        if (!VisibleCave(x)) continue;
                        Include(x + .5f);
                        break;
                    }
                    float halfView = Mathf.Max(18, (maxX - minX) * .5f);
                    focusX = Mathf.Clamp(focusX, maxX - halfView, minX + halfView);
                    size = Mathf.Max(size, halfView * host.Coordinates.CellWidth / host.WorldCamera.aspect);

                    bool VisibleCave(int x)
                    {
                        for (int y = (int)focusY - 1; y >= 0; y--)
                        {
                            var candidate = new Spatial.CellCoord(x, y);
                            if (host.World.Grid.TryGetCell(candidate, out var cell) && cell.IsNaturalCavity &&
                                LocalExplorationVisibility.CanInspect(host.World, candidate)) return true;
                        }
                        return false;
                    }
                }
            }
            host.WorldCamera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(
                new Vector3(focusX, focusY + 1.7f, -10));
            host.WorldCamera.orthographicSize = size;
        }
    }
}
