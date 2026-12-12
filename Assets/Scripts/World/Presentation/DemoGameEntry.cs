using System;
using System.Collections;
using DungeonStory.World.Environment;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    public sealed class DemoGameEntry : MonoBehaviour
    {
        [SerializeField] private DemoScenarioSO scenario;
        [SerializeField] private GridWorldBehaviour host;
        private bool restoring;
        private GridSandboxTools tools;
        private Button back;
        private void Awake()
        {
            if (!scenario || !host) throw new InvalidOperationException("Demo scene configuration is incomplete.");
            if (DemoLaunch.World == null && !DemoLaunch.Continue) { SceneManager.LoadScene(scenario.TitleScene); return; }
            tools = host.GetComponent<GridSandboxTools>();
            if (!string.Equals(DemoLaunch.SavePath, scenario.SavePath, StringComparison.Ordinal))
                throw new InvalidOperationException("Demo scene save slot does not match its launch scenario.");
            tools.UseSaveSlot(scenario.SavePath);
            restoring = DemoLaunch.Continue;
            var world = DemoLaunch.World;
            var inputs = DemoLaunch.Inputs;
            if (restoring) world = scenario.Grid.CreateWorld(null, out inputs);
            host.InitializePreparedWorld(world, inputs);
            host.SetSimulationSpeed(0);
            DemoLaunch.Clear();
        }
        private IEnumerator Start()
        {
            if (tools == null) yield break;
            yield return null;
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            if (restoring && !tools.LoadCheckpoint())
            {
                // The candidate is not a recovered game. Never let its save command replace the failed slot.
                tools.enabled = false;
                root.Clear();
                var failure = new VisualElement();
                failure.style.flexGrow = 1; failure.style.justifyContent = Justify.Center;
                failure.style.alignItems = Align.Center; failure.style.backgroundColor = new Color(.05f, .09f, .08f);
                failure.Add(new Label("저장을 불러오지 못했습니다. 원본 저장은 유지됩니다."));
                failure.Add(new Label(tools.LastPersistenceError));
                failure.Add(new Button(() => SceneManager.LoadScene(scenario.TitleScene)) { name = "demo-return-unsaved", text = "타이틀로" });
                root.Add(failure);
                yield break;
            }
            else if (!restoring) host.SetSimulationSpeed(1);
            var debug = root.Q("debug-tools"); if (debug != null) debug.style.display = DisplayStyle.None;
            root.AddToClassList("play-hud");
            back = new Button(SaveAndReturn) { name = "demo-return-title", text = "저장 후 타이틀" };
            root.Q<Foldout>("game-menu").Add(back);
            var workers = host.World.Construction.Workforce.WorkerSnapshots;
            float focusY = workers.Count > 0 ? workers[0].Cell.Y : 0;
            float focusX = host.World.Grid.Width * .5f;
            float size = focusX / host.WorldCamera.aspect + 1;
            if (!restoring && workers.Count > 0)
            {
                int left = workers[0].Cell.X, right = left;
                foreach (var worker in workers)
                {
                    left = Mathf.Min(left, worker.Cell.X);
                    right = Mathf.Max(right, worker.Cell.X);
                }
                focusX = (left + right + 1) * .5f;
                size = Mathf.Max(5, (right - left + 9) * .5f / host.WorldCamera.aspect);
            }
            host.WorldCamera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(
                new Vector3(focusX, focusY + 1.7f, -10));
            host.WorldCamera.orthographicSize = size;
        }
        private void SaveAndReturn()
        {
            if (!tools.SaveCheckpoint())
            { host.GetComponent<UIDocument>().rootVisualElement.Q<Label>("status").text = tools.LastPersistenceError; return; }
            SceneManager.LoadScene(scenario.TitleScene);
        }
        private void OnDestroy() { if (back != null) back.clicked -= SaveAndReturn; }
    }
}
