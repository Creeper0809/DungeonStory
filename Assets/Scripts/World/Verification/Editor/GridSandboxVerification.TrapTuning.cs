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
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.Rendering;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private const string TrapProofSession = "DungeonStory.TrapTuningPlayProof";
        private static IEnumerator trapProof;
        public static void RequestTrapTuningPlay()
        {
            RequireBatch(); TrapTuningContentAuthoring.EnsureContent(); SessionState.SetBool(ActiveKey, false);
            SessionState.SetBool(TrapProofSession, true);
            SessionState.SetFloat(TrapProofSession + ".start", (float)EditorApplication.timeSinceStartup);
            EditorSceneManager.OpenScene(ScenePath); EditorApplication.isPlaying = true;
        }
        [InitializeOnLoadMethod]
        private static void InstallTrapProofObserver()
        { EditorApplication.update -= ObserveTrapProof; EditorApplication.update += ObserveTrapProof; }
        private static void ObserveTrapProof()
        {
            if (!SessionState.GetBool(TrapProofSession, false)) return;
            try
            {
                if (error != null) throw new InvalidOperationException(error);
                if (EditorApplication.timeSinceStartup - SessionState.GetFloat(TrapProofSession + ".start", 0) > 115)
                    throw new TimeoutException("Trap tuning proof did not complete in the isolated Play window.");
                if (!EditorApplication.isPlaying) return;
                if (trapProof == null)
                {
                    host = SceneManager.GetActiveScene().GetRootGameObjects().Select(value => value.GetComponent<GridWorldBehaviour>()).Single(value => value != null);
                    if (host.World == null) return;
                    trapProof = CaptureTrapTuningProof();
                }
                if (trapProof.MoveNext()) return;
                SessionState.SetBool(TrapProofSession, false); (trapProof as IDisposable)?.Dispose(); trapProof = null;
                Finish(true, "TRAP_TUNING=PASS authored SO frames, actual facility reservations, UI commands, physical consumed/reusable/recovered stock, body impact, heat/gas, pending cancellation and JSON continuation.");
            }
            catch (Exception failure)
            {
                SessionState.SetBool(TrapProofSession, false); (trapProof as IDisposable)?.Dispose(); trapProof = null;
                Debug.LogException(failure); Finish(false, failure.ToString());
            }
        }
        private static GridWorld CreateTrapProofWorld()
        {
            var catalog = Object.Instantiate(AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(TrapTuningContentAuthoring.Root + "/WorldCatalog.asset"));
            var routine = Object.Instantiate(AssetDatabase.LoadAssetAtPath<ResidentRoutineSO>(TrapTuningContentAuthoring.Root + "/Daily resident routine.asset"));
            try
            {
                using (var data = new SerializedObject(routine))
                {
                    data.FindProperty("workSeconds").floatValue = 10000; data.FindProperty("freeSeconds").floatValue = 0;
                    var needs = data.FindProperty("needs");
                    for (int i = 0; i < needs.arraySize; i++)
                    {
                        var row = needs.GetArrayElementAtIndex(i);
                        row.FindPropertyRelative("initialSatisfaction").floatValue = row.FindPropertyRelative("maximum").floatValue;
                        row.FindPropertyRelative("perSecond").floatValue = 0; row.FindPropertyRelative("workPerSecond").floatValue = 0;
                    }
                    data.ApplyModifiedPropertiesWithoutUndo();
                }
                using (var data = new SerializedObject(catalog)) { data.FindProperty("residentRoutine").objectReferenceValue = routine; data.ApplyModifiedPropertiesWithoutUndo(); }
                var world = catalog.CreateWorld(20, 1, new CellData(TerrainKind.Ground, CellArea.Interior));
                var edges = new List<BoundaryEdit>();
                foreach (int x in new[] { 0, 10, 20 }) edges.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Vertical), new CellBoundary(BoundaryKind.Wall)));
                for (int x = 0; x < 20; x++)
                {
                    edges.Add(new BoundaryEdit(new BoundaryCoord(x, 0, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Floor)));
                    edges.Add(new BoundaryEdit(new BoundaryCoord(x, 1, BoundaryAxis.Horizontal), new CellBoundary(BoundaryKind.Roof)));
                }
                Assert.That(world.TryChangeBoundaries(edges, out _, out _), Is.True);
                foreach (var entry in new[] { ("impact-proof", TrapTuningContentAuthoring.ImpactFacility, 4), ("spray-proof", TrapTuningContentAuthoring.SprayFacility, 12) })
                    Assert.That(world.Facilities.TryPlaceForSetup(entry.Item1, entry.Item2, new CellCoord(entry.Item3, 0), 0, out var reason), Is.True, reason);
                foreach (var entry in new[] { ("trap:impact-witness", 5), ("trap:spray-witness", 13) })
                {
                    Assert.That(world.Construction.Workforce.TryAdd(entry.Item1, new CellCoord(entry.Item2, 0), 4), Is.True);
                    Assert.That(world.Residents.TryEnroll(entry.Item1), Is.True);
                }
                Assert.That(world.Facilities.TryDepositItem("impact-proof", "stone", 8), Is.True);
                return world;
            }
            finally { Object.DestroyImmediate(routine); Object.DestroyImmediate(catalog); }
        }
        private static IEnumerator CaptureTrapTuningProof()
        {
            var world = CreateTrapProofWorld(); host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
            var document = host.GetComponent<UIDocument>(); var root = document.rootVisualElement;
            capturedPanel = document.panelSettings; previousUiTarget = capturedPanel.targetTexture;
            uiTarget = new RenderTexture(2560, 1440, 24, RenderTextureFormat.ARGB32); Assert.That(uiTarget.Create(), Is.True);
            capturedPanel.targetTexture = uiTarget;
            var camera = host.WorldCamera; var previousCameraTarget = camera.targetTexture; camera.targetTexture = uiTarget;
            CultivationCamera(1, 18);
            var trace = new List<string> { "stage\tstone\tground_stone\tfluid\tshots\tcooldown\tarmed\tpending\tbody_health\ttemperature\tgas" };
            var checks = new List<string>();
            var ambient = new EnvironmentStepInputs(20, 100);
            FacilitySnapshot Facility(string id)
            { Assert.That(world.Facilities.TryGetSnapshot(id, out var snapshot), Is.True); return snapshot; }
            double Health(string actor)
            { double health = 0; for (int i = 0; i < world.Bodies.GetPartCount(actor); i++) { Assert.That(world.Bodies.TryReadPart(actor, i, out var part), Is.True); health += part.Health; } return health; }
            int GroundStone() => world.Construction.Ground.PileSnapshots.Sum(pile => pile.Inventory.Count("stone"));
            void Tick(double seconds)
            { for (double left = seconds; left > 1e-9; left -= .1) world.Tick(Math.Min(.1, left), ambient); }
            void Record(string stage)
            {
                var impact = Facility("impact-proof"); var spray = Facility("spray-proof"); var state = world.DefenseTuning.Read("impact-proof");
                world.Environment.Query.TryGetValue(EnvironmentChannels.Temperature, new CellCoord(13, 0), out float temperature);
                world.Environment.Query.TryGetValue("trap:steam", new CellCoord(13, 0), out float gas);
                trace.Add(FormattableString.Invariant($"{stage}\t{impact.Inventory.Count("stone")}\t{GroundStone()}\t{spray.FluidUnits}\t{world.Defense.Shots}\t{state.Cooldown:R}\t{state.Armed}\t{state.Pending}\t{Health("trap:impact-witness"):R}\t{temperature:R}\t{gas:R}"));
            }
            TrapLoadoutDefinition Select(string payload, int units)
            {
                var state = world.DefenseTuning.Read("impact-proof");
                var definition = state.Frame.AllowedPayloads.Single(value => value.Id == payload);
                return new TrapLoadoutDefinition(new[] { new TrapLoadoutSelection("charge", definition, units) }, state.Desired.Area, state.Desired.Trigger, state.Desired.Target, state.Desired.Eligibility);
            }
            void Configure(TrapLoadoutDefinition selected)
            { Assert.That(world.DefenseTuning.TryConfigure("impact-proof", selected, out var reason), Is.True, reason); }
            void Arm(string id)
            { Assert.That(world.DefenseTuning.TrySetArmed(id, true, out var reason), Is.True, reason); }
            void Disarm(string id)
            { Assert.That(world.DefenseTuning.TrySetArmed(id, false, out var reason), Is.True, reason); }
            void Click(string name)
            {
                var button = root.Q<Button>(name); Assert.That(button, Is.Not.Null, name); Assert.That(button.enabledInHierarchy, Is.True, name);
                using var submit = NavigationSubmitEvent.GetPooled(); submit.target = button; button.SendEvent(submit);
            }
            try
            {
                yield return null;
                if (!root.Q("toolbar").ClassListContains("industry-active")) { SelectTool("facility-panel"); yield return null; }
                Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(new CellCoord(4, 0))), Is.True); SelectTool("facility-inspect");
                yield return null; yield return null;
                var armed = root.Q<Toggle>("trap-tuning-armed"); Assert.That(armed, Is.Not.Null, "Actual trap tuning UI must be connected.");
                Assert.That(armed.worldBound.width, Is.GreaterThan(0)); armed.value = true;
                Assert.That(world.DefenseTuning.Read("impact-proof").Armed, Is.True);
                double healthBefore = Health("trap:impact-witness"); Tick(.1); Disarm("impact-proof");
                Assert.That(Facility("impact-proof").Inventory.Count("stone"), Is.EqualTo(7));
                Assert.That(Health("trap:impact-witness"), Is.LessThan(healthBefore)); checks.Add("Actual UI arms the SO trap; one physical stone consumed and common body damaged."); Record("impact");
                double cooldown = world.DefenseTuning.Read("impact-proof").Cooldown; Tick(.2);
                Assert.That(Facility("impact-proof").Inventory.Count("stone"), Is.EqualTo(7));
                Assert.That(world.DefenseTuning.Read("impact-proof").Cooldown, Is.LessThan(cooldown));
                var quantity = root.Q<IntegerField>("trap-slot-units-1"); Assert.That(quantity, Is.Not.Null); quantity.value = 2; Click("trap-tuning-apply");
                Assert.That(world.DefenseTuning.Read("impact-proof").Desired.Selections[0].Units, Is.EqualTo(2));
                Assert.That(world.DefenseTuning.Read("impact-proof").Armed, Is.False); Arm("impact-proof"); Tick(1); Disarm("impact-proof");
                Assert.That(Facility("impact-proof").Inventory.Count("stone"), Is.EqualTo(5)); checks.Add("Actual UI changes quantity; existing rearm progress is retained and next activation consumes two."); Record("quantity-two");
                Configure(Select(TrapTuningContentAuthoring.ReusablePayload, 1)); Arm("impact-proof"); Tick(1); Disarm("impact-proof");
                Assert.That(Facility("impact-proof").Inventory.Count("stone"), Is.EqualTo(5)); checks.Add("Reusable striker remains a held physical component and is not consumed."); Record("reusable");
                Configure(Select(TrapTuningContentAuthoring.RecoverPayload, 1)); int groundBefore = GroundStone(); Arm("impact-proof"); Tick(1); Disarm("impact-proof");
                Assert.That(Facility("impact-proof").Inventory.Count("stone"), Is.EqualTo(4)); Assert.That(GroundStone(), Is.EqualTo(groundBefore + 1));
                checks.Add("Recoverable stone moves to the actual ground inventory without duplication."); Record("recovered");
                var previous = world.DefenseTuning.Read("impact-proof").Applied;
                Configure(Select(TrapTuningContentAuthoring.StonePayload, 8));
                Assert.That(world.DefenseTuning.Read("impact-proof").Pending, Is.True);
                Assert.That(world.DefenseTuning.TrySetArmed("impact-proof", true, out _), Is.False);
                Configure(previous); Assert.That(world.DefenseTuning.Read("impact-proof").Pending, Is.False);
                Assert.That(Facility("impact-proof").Inventory.Count("stone"), Is.EqualTo(4)); checks.Add("Canceling an unfilled loadout preserves the original stock and rearm state."); Record("pending-cancel");
                int beforeReject = Facility("impact-proof").Inventory.Count("stone");
                var incompatible = Select(TrapTuningContentAuthoring.SprayPayload, 1);
                Assert.That(world.DefenseTuning.Preview("impact-proof", incompatible).Valid, Is.False);
                Assert.That(world.DefenseTuning.TryConfigure("impact-proof", incompatible, out _), Is.False);
                Assert.That(Facility("impact-proof").Inventory.Count("stone"), Is.EqualTo(beforeReject)); checks.Add("Catalog-known but slot-incompatible fluid payload is rejected without consumption.");
                var saved = JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
                File.WriteAllText(EvidencePath("trap-before-restore.json"), JsonUtility.ToJson(saved, true));
                double savedCooldown = world.DefenseTuning.Read("impact-proof").Cooldown; int savedShots = world.Defense.Shots;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(saved, world, out var loaded, out var restoreReason), Is.True, restoreReason);
                world = loaded; host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
                Assert.That(world.Defense.Shots, Is.EqualTo(savedShots)); Assert.That(world.DefenseTuning.Read("impact-proof").Cooldown, Is.EqualTo(savedCooldown));
                Assert.That(Facility("impact-proof").Inventory.Count("stone"), Is.EqualTo(4));
                int stoneBeforeResume = Facility("impact-proof").Inventory.Count("stone") + GroundStone();
                double healthBeforeResume = Health("trap:impact-witness");
                Configure(Select(TrapTuningContentAuthoring.StonePayload, 1)); Arm("impact-proof"); Tick(1); Disarm("impact-proof");
                Record("restored-resume-attempt");
                File.WriteAllText(EvidencePath("trap-after-restore.json"), JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world), true));
                Assert.That(world.Defense.Shots, Is.EqualTo(savedShots + 1));
                Assert.That(Facility("impact-proof").Inventory.Count("stone") + GroundStone(), Is.EqualTo(stoneBeforeResume - 1),
                    "One stone is consumed after restore; the previously dropped stone may be hauled back through ordinary restocking.");
                Assert.That(Facility("impact-proof").Inventory.Count("stone"), Is.EqualTo(4));
                Assert.That(GroundStone(), Is.Zero);
                Assert.That(Health("trap:impact-witness"), Is.LessThan(healthBeforeResume));
                checks.Add("JSON restore retains stock and cooldown without replay; the next shot consumes one while a resident returns the dropped stone through ordinary hauling."); Record("restored-resumed");
                Assert.That(world.Facilities.TryFillFluid("spray-proof", "water", 6), Is.True);
                Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.Temperature, new CellCoord(13, 0), out float priorTemperature), Is.True);
                Arm("spray-proof"); Tick(.1); Disarm("spray-proof");
                Assert.That(Facility("spray-proof").FluidUnits, Is.EqualTo(5));
                // The authored built-in room-temperature owner commits accumulated heat every 1 game second.
                Tick(1);
                Assert.That(world.Environment.Query.TryGetValue(EnvironmentChannels.Temperature, new CellCoord(13, 0), out float temperature), Is.True);
                Assert.That(temperature, Is.GreaterThan(priorTemperature));
                Assert.That(world.Environment.Query.TryGetValue("trap:steam", new CellCoord(13, 0), out float gas), Is.True); Assert.That(gas, Is.GreaterThan(0));
                checks.Add("The second SO frame consumes actual water and sends heat plus gas to their environment owners."); Record("heat-gas");
                Assert.That(host.Selection.TrySelect(host.Coordinates.GetCellCenterWorld(new CellCoord(12, 0))), Is.True); SelectTool("facility-inspect");
                yield return null; yield return null;
                RenderPipeline.SubmitRenderRequest(camera, new RenderPipeline.StandardRequest { destination = uiTarget });
                CaptureUi("trap-tuning-final.png", root.Q("trap-tuning-settings"));
                File.WriteAllText(EvidencePath("trap-tuning-play.txt"), "PASS\n" + string.Join("\n", checks) + "\nFixture stock was prepared by public setup commands; runtime firing used actual facility supply and effects.\n");
                File.WriteAllText(EvidencePath("trap-tuning-final.json"), JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world), true));
            }
            finally
            { host.SetSimulationSpeed(0); camera.targetTexture = previousCameraTarget; File.WriteAllLines(EvidencePath("trap-tuning-stages.tsv"), trace); }
        }
    }
}
