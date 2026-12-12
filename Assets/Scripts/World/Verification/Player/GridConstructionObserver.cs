#if DUNGEONSTORY_GRID_RENDERED_QA
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using DungeonStory.World.Construction;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using UnityEngine;
using UnityEngine.UIElements;

namespace DungeonStory.World.Presentation
{
    // Opt-in observation of the construction trial at normal game speed.
    [DefaultExecutionOrder(500)]
    internal sealed class GridConstructionObserver : MonoBehaviour
    {
        private GridWorldBehaviour host;
        private string followedWorkerId;
        private Camera cameraView;
        private Label caption, marker;
        private Font koreanFont;
        private const int FollowIndex = 2;
        private double nextReadout;
        private float timeStarted;
        private bool recording, checkedCamera, industrial;
        private GridSortingWatch sorting;
        private GridCommissionedLines lines;
        private static readonly string[] LineParts = { "source-tank", "pipe", "processor", "belt-1", "belt-2", "belt-3", "warehouse",
            "generator", "wire-1", "wire-2", "lamp" };
        private string[] firstLineIds;
        private Label processorLabel, beltLabel, warehouseLabel;
        private bool commissioned;
        private float commissionedAt;
        private int completedParts, cargoMask, storedMeals;
        private bool constructionInView;
        private const float IndustrialTimeout = 240f;
        private const int CaptureHz = 10;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void Install()
        {
            var args = System.Environment.GetCommandLineArgs();
            if (Array.IndexOf(args, "-gridConstructionWatch") >= 0 || Array.IndexOf(args, "-gridIndustrialWatch") >= 0
                || Array.IndexOf(args, "-gridSortingWatch") >= 0)
                new GameObject("Construction observation").AddComponent<GridConstructionObserver>();
        }

        private void Start()
        {
            var args = System.Environment.GetCommandLineArgs();
            bool watchSorting = Array.IndexOf(args, "-gridSortingWatch") >= 0;
            industrial = !watchSorting && Array.IndexOf(args, "-gridIndustrialWatch") >= 0;
            host = FindFirstObjectByType<GridWorldBehaviour>();
            var world = new GridWorld(watchSorting ? 192 : 25, watchSorting ? 144 : 30, new CellData(TerrainKind.Ground, CellArea.Interior));
            var floors = new List<BoundaryEdit>();
            GridCrowdConstructionTrial.AppendFloors(floors, false);
            if (!world.TryChangeBoundaries(floors, out _, out var failure)) throw new InvalidOperationException(failure.ToString());
            if (watchSorting) GridCrowdConstructionTrial.Setup(world, false, false, sorting: true);
            else if (industrial)
            {
                GridCrowdConstructionTrial.Setup(world, false, true);
                lines = new GridCommissionedLines();
                firstLineIds = Array.ConvertAll(LineParts, part => GridCommissionedLines.Id(0, part));
            }
            else GridCrowdConstructionTrial.Setup(world, false);
            host.ReplaceWorld(world, host.Coordinates);
            followedWorkerId = world.Construction.Workforce.WorkerSnapshots[FollowIndex].Id;
            cameraView = host.WorldCamera;
            cameraView.orthographicSize = host.Coordinates.CellHeight * 2.8f;
            host.SetSimulationSpeed(industrial || watchSorting ? 4 : 1);
            GridCrowdConstructionTrial.ReleaseWorkers(world);
            var root = host.GetComponent<UIDocument>().rootVisualElement;
            foreach (var child in root.Children()) child.style.display = DisplayStyle.None;
            cameraView.rect = new Rect(0, 0, 1, 1);
            koreanFont = Font.CreateDynamicFontFromOSFont("Malgun Gothic", 24);
            caption = MakeLabel(root, 24);
            caption.style.left = 18; caption.style.top = 18;
            marker = MakeLabel(root, 16);
            marker.text = "▼  03";
            marker.style.color = new Color(1f, .91f, .38f);
            if (watchSorting)
                sorting = new GridSortingWatch(host, caption, marker, size => MakeLabel(root, size), PlaceLabel);
            else if (industrial)
            {
                processorLabel = MakeLabel(root, 19); beltLabel = MakeLabel(root, 19); warehouseLabel = MakeLabel(root, 19);
                var anchor = GridCommissionedLines.Anchor(0);
                // Frame all seven upper cells and both rows, with room for labels.
                cameraView.orthographicSize = Mathf.Max(2.75f * host.Coordinates.CellHeight, 4.55f * host.Coordinates.CellWidth / cameraView.aspect);
                cameraView.transform.position = CellPoint(anchor.X + 3.5f, anchor.Y + .2f) - host.Coordinates.Normal * 10;
                marker.text = "발전기 · 전선";
                processorLabel.text = "식사 가공기";
                beltLabel.text = "운반 벨트";
                warehouseLabel.text = "창고";
            }
            else cameraView.transform.position = WorkerPoint(FollowedWorker()) - host.Coordinates.Normal * 10;
            timeStarted = Time.realtimeSinceStartup;
            recording = Array.IndexOf(args, "-gridRecordWorkshop") >= 0;
            if (recording) StartCoroutine(Record());
        }

        private Label MakeLabel(VisualElement root, int size)
        {
            var label = new Label { pickingMode = PickingMode.Ignore };
            label.style.position = Position.Absolute;
            label.style.backgroundColor = new Color(.03f, .06f, .09f, .91f);
            label.style.color = Color.white;
            label.style.fontSize = size;
            label.style.unityFontDefinition = FontDefinition.FromFont(koreanFont);
            label.style.paddingLeft = 10; label.style.paddingRight = 10;
            label.style.paddingTop = 4; label.style.paddingBottom = 5;
            root.Add(label);
            return label;
        }

        private ConstructionWorkerSnapshot FollowedWorker()
        {
            if (host.World.Construction.Workforce.TryReadWorker(followedWorkerId, out var resident)) return resident;
            throw new InvalidOperationException("Observed resident missing: " + followedWorkerId);
        }

        private Vector3 WorkerPoint(ConstructionWorkerSnapshot worker)
        {
            var position = GridFacilityView.WorkerPosition(worker, FollowIndex);
            return host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(position.x, position.y));
        }

        private void LateUpdate()
        {
            if (sorting != null)
            {
                sorting.Observe();
                if (!recording && (sorting.Complete || sorting.Failed || Time.realtimeSinceStartup - timeStarted > IndustrialTimeout))
                    Application.Quit(sorting.Complete ? 0 : 1);
                return;
            }
            if (industrial)
            {
                ObserveFactory();
                return;
            }
            var worker = FollowedWorker();
            var position = WorkerPoint(worker);
            cameraView.transform.position = Vector3.Lerp(cameraView.transform.position, position - host.Coordinates.Normal * 10,
                1 - Mathf.Exp(-5 * Time.unscaledDeltaTime));
            var screen = cameraView.WorldToScreenPoint(position);
            if (!checkedCamera && Time.realtimeSinceStartup - timeStarted > .5f)
            {
                checkedCamera = true;
                if (!float.IsFinite(screen.x) || !float.IsFinite(screen.y) || screen.z <= 0)
                    throw new InvalidOperationException("Construction observer lost the tracked resident's camera projection.");
            }
            var point = RuntimePanelUtils.ScreenToPanel(marker.panel, new Vector2(screen.x, Screen.height - screen.y));
            marker.style.left = point.x - 17;
            marker.style.top = point.y - Mathf.Max(26, marker.resolvedStyle.height) - 10;
            if (Time.unscaledTimeAsDouble >= nextReadout)
            {
                nextReadout = Time.unscaledTimeAsDouble + .1;
                string item = worker.Bag.FirstItem();
                string cargo = item == null ? "빈손" : (item == "wood" ? "목재" : item == "stone" ? "석재" : item) + " " + worker.Bag.CountedTotal + "개";
                string stage = worker.Stage switch {
                    ConstructionWorkerStage.ToSupply => "보급소로 이동",
                    ConstructionWorkerStage.ToSite => "현장으로 운반",
                    ConstructionWorkerStage.ToRestockSupply => "보충 물품을 받으러 이동",
                    ConstructionWorkerStage.ToRestockDestination => "시설로 보충 물품 운반",
                    ConstructionWorkerStage.Building => worker.NextCell.HasValue ? "시공 위치로 이동" : "시공 중",
                    _ => "다음 작업 대기" };
                caption.text = $"주민 03    {stage}    ·    {cargo}\n납품 {worker.DeliveredUnits}개    ·    시공 {worker.LabourSeconds:F1}초";
            }
            if (!recording && Time.realtimeSinceStartup - timeStarted > 108) Application.Quit();
        }

        private Vector3 CellPoint(float x, float y) =>
            host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(x, y));

        private void PlaceLabel(Label label, float x, float y)
        {
            var screen = cameraView.WorldToScreenPoint(CellPoint(x, y));
            var point = RuntimePanelUtils.ScreenToPanel(label.panel, new Vector2(screen.x, Screen.height - screen.y));
            float width = label.resolvedStyle.width, height = label.resolvedStyle.height;
            label.style.left = point.x - (float.IsFinite(width) ? width * .5f : 0);
            label.style.top = point.y - (float.IsFinite(height) ? height * .5f : 0);
        }

        private void ObserveFactory()
        {
            var world = host.World;
            lines.Observe(world);
            if (!commissioned && lines.IsCommissioned(0))
            {
                commissioned = true;
                commissionedAt = Time.realtimeSinceStartup;
                host.SetSimulationSpeed(1);
            }

            if (Time.unscaledTimeAsDouble >= nextReadout)
            {
                nextReadout = Time.unscaledTimeAsDouble + .1;
                completedParts = 0;
                int delivered = 0;
                double labour = 0;
                foreach (string id in firstLineIds)
                {
                    if (world.Facilities.TryGetSnapshot(id, out _)) completedParts++;
                }
                foreach (var site in world.Construction.SiteSnapshots)
                {
                    if (Array.IndexOf(firstLineIds, site.Id) < 0) continue;
                    delivered += site.Delivered.Total;
                    labour += site.WorkDone;
                }
                constructionInView = !commissioned && completedParts < firstLineIds.Length && (labour > 0 || delivered > 0);
                world.Facilities.TryGetSnapshot(firstLineIds[2], out var processor);
                world.Facilities.TryGetSnapshot(firstLineIds[6], out var warehouse);
                cargoMask = 0;
                for (int i = 0; i < 3; i++)
                    if (world.Facilities.TryGetSnapshot(firstLineIds[3 + i], out var belt) && belt.Inventory.Count("meal") > 0) cargoMask |= 1 << i;
                storedMeals = warehouse.Inventory.Count("meal");
                var anchor = GridCommissionedLines.Anchor(0);
                PlaceLabel(marker, anchor.X + 1.2f, anchor.Y - 1.15f);
                PlaceLabel(processorLabel, anchor.X + 2.5f, anchor.Y + 1.15f);
                PlaceLabel(beltLabel, anchor.X + 4.65f, anchor.Y - .18f);
                PlaceLabel(warehouseLabel, anchor.X + 6.5f, anchor.Y + 1.15f);
                if (commissioned)
                {
                    caption.text = $"제1 공장 가동    1배속\n가공기 전력 {processor.PowerFraction:P0}    ·    식사 출고 {processor.UnitsDispatched}개    ·    창고 보관 {storedMeals}개";
                    warehouseLabel.text = $"창고  {storedMeals}개";
                }
                else caption.text = $"제1 공장 건설    4배속\n준공 {completedParts}/{firstLineIds.Length}곳    ·    미완공 현장 자재 {delivered}개    ·    현장 작업 {labour:F1}초";
            }
            if (!recording && (commissioned && storedMeals >= 4 && Time.realtimeSinceStartup - commissionedAt >= 12
                || Time.realtimeSinceStartup - timeStarted > IndustrialTimeout)) Application.Quit();
        }

        private IEnumerator Record()
        {
            string folder = Path.Combine(Path.GetDirectoryName(Application.consoleLogPath), "frames");
            Directory.CreateDirectory(folder);
            bool showPlant = industrial || sorting != null;
            int width = showPlant ? 1280 : 960, height = showPlant ? 720 : 540;
            var full = new RenderTexture(Screen.width, Screen.height, 0, RenderTextureFormat.ARGB32);
            var small = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32);
            var pixels = new Texture2D(width, height, TextureFormat.RGB24, false);
            var endOfFrame = new WaitForEndOfFrame();
            var initialTarget = RenderTexture.active;
            int frame = 0, early = 0, late = 0, active = 0, capturedBelts = 0, deliveries = 0, previousStock = 0;
            float next = timeStarted + .1f;
            try
            {
                full.Create(); small.Create();
                while (Time.realtimeSinceStartup - timeStarted < (showPlant ? IndustrialTimeout : 36))
                {
                    yield return endOfFrame;
                    float now = Time.realtimeSinceStartup;
                    if (now < next) continue;
                    if (sorting != null)
                    {
                        next = now + 1f / CaptureHz;
                        if (sorting.FinishedRecording) break;
                        if (!sorting.ShouldCapture()) continue;
                    }
                    else if (industrial)
                    {
                        next = now + 1f / CaptureHz;
                        if (!commissioned)
                        {
                            // Record the work itself and a later stage. Omit the travel/wait between these windows.
                            if (!constructionInView) continue;
                            if (early < 35) early++;
                            else if (completedParts >= 5 && late < 25) late++;
                            else continue;
                        }
                        else
                        {
                            if (active >= 140) break;
                            active++;
                            capturedBelts |= cargoMask;
                            if (storedMeals > previousStock) deliveries++;
                            previousStock = storedMeals;
                        }
                    }
                    else next += .1f;
                    var old = RenderTexture.active;
                    try
                    {
                        ScreenCapture.CaptureScreenshotIntoRenderTexture(full);
                        if (showPlant && SystemInfo.graphicsUVStartsAtTop)
                            Graphics.Blit(full, small, new Vector2(1, -1), new Vector2(0, 1));
                        else Graphics.Blit(full, small);
                        RenderTexture.active = small;
                        pixels.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                    }
                    finally { RenderTexture.active = old; }
                    File.WriteAllBytes(Path.Combine(folder, frame.ToString("D4") + ".jpg"), pixels.EncodeToJPG(88));
                    frame++;
                    sorting?.FrameSaved();
                    if (industrial && active >= 90 && deliveries >= 3 && capturedBelts == 7) break;
                }
            }
            finally
            {
                if (RenderTexture.active == full || RenderTexture.active == small) RenderTexture.active = initialTarget;
                full.Release(); small.Release(); Destroy(full); Destroy(small); Destroy(pixels);
            }
            if (sorting != null)
            {
                UnityEngine.Debug.Log(sorting.Result(frame));
                Application.Quit(sorting.Verified ? 0 : 1);
            }
            else if (industrial)
            {
                bool shown = early > 0 && commissioned && deliveries >= 3 && capturedBelts == 7;
                UnityEngine.Debug.Log($"INDUSTRIAL_OBSERVATION frames={frame}, construction={early + late}, operation={active}, commissioned={commissioned}, beltMask={capturedBelts}, arrivals={deliveries}, stock={storedMeals}, verified={shown}");
                Application.Quit(shown ? 0 : 1);
            }
            else
            {
                var worker = FollowedWorker();
                UnityEngine.Debug.Log($"WORKSHOP_OBSERVATION frames={frame}, moved={worker.WalkedSteps}, delivered={worker.DeliveredUnits}, labour={worker.LabourSeconds:F1}");
                Application.Quit();
            }
        }
    }
}
#endif
