using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using DungeonStory.Tests.ResourceSitesContracts;
using DungeonStory.World.Content;
using DungeonStory.World.Environment;
using DungeonStory.World.Liquids;
using DungeonStory.World.Persistence;
using DungeonStory.World.ResourceSites;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static void VerifyDrainageContracts()
        {
            DrainageAuthoring.EnsureAssets();
            Assert.That(EditorApplication.ExecuteMenuItem("DungeonStory/Content/Append New Published Identities"), Is.True);
            var lines = new List<string>(); var errors = new List<Exception>();
            var type = typeof(DrainageContractTests);
            foreach (var method in type.GetMethods().Where(m => m.GetCustomAttribute<TestAttribute>() != null || m.GetCustomAttributes<TestCaseAttribute>().Any()))
            foreach (var arguments in method.GetCustomAttributes<TestCaseAttribute>().Select(c => c.Arguments).DefaultIfEmpty(Array.Empty<object>()))
            {
                var fixture = Activator.CreateInstance(type);
                try
                {
                    foreach (var setup in type.GetMethods().Where(m => m.GetCustomAttribute<SetUpAttribute>() != null)) setup.Invoke(fixture, null);
                    method.Invoke(fixture, arguments); lines.Add("PASS " + method.Name + "(" + string.Join(",", arguments) + ")");
                }
                catch (TargetInvocationException e) { lines.Add("FAIL " + method.Name + "\n" + e.InnerException); errors.Add(e.InnerException ?? e); }
                finally { foreach (var teardown in type.GetMethods().Where(m => m.GetCustomAttribute<TearDownAttribute>() != null)) teardown.Invoke(fixture, null); }
            }
            File.WriteAllLines(EvidencePath("drainage-contracts.txt"), lines);
            if (errors.Count > 0) throw new AggregateException("Drainage contracts failed.", errors);
        }

        private static IEnumerator CaptureDrainage(VisualElement root)
        {
            const int width = 20, height = 7;
            var cells = new CellData[width * height];
            for (int y = 0; y < height; y++) for (int x = 0; x < width; x++)
            {
                bool rock = y == 0 || y == 1 && x != 5 && (x < 13 || x > 15);
                cells[y * width + x] = new CellData(TerrainKind.Ground, rock ? CellArea.Blocked : CellArea.Exterior, isNaturalTerrain: rock);
            }
            var intake = new CellCoord(5, 1);
            var setup = new NaturalEnvironmentSetup(new LiquidDefinition("water", 100, 20, .1),
                new[] { new LiquidCellVolume(intake, "water", 80) },
                new[] { new ResourceSiteDefinition("drainage-proof-inflow", "water", 5, true) },
                new[] { new ResourceSitePlacement("inflow", "drainage-proof-inflow", intake) });
            var catalog = AssetDatabase.LoadAssetAtPath<WorldContentCatalogSO>(WaterCycleAuthoring.CatalogPath);
            var world = catalog.CreateWorld(width, height, new CellData(TerrainKind.Ground, CellArea.Exterior), null,
                Array.Empty<BuilderProfileSO>(), cells, setup);
            Place("power", "generator", 3); Place("drain", "drainage-pump", 4);
            for (int x = 5; x <= 11; x++) Place("pipe-" + x, "pipe", x);
            Place("outlet", "drainage-outlet", 12);
            host.ReplaceWorld(world, host.Coordinates); host.SetSimulationSpeed(0);
            host.WorldCamera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(9.5f, 2.5f, -10));
            host.WorldCamera.orthographicSize = 4.3f;
            for (int i = 0; i < 8; i++) yield return null;
            // Exercise the actual selected facility UI before recording the unobscured water route.
            root.Q("toolbar").style.display = DisplayStyle.Flex;
            if (root.Q("toolbar").ClassListContains("industry-active")) SelectTool("facility-panel");
            var backgroundInput = InputSystem.settings.backgroundBehavior;
            var editorInput = InputSystem.settings.editorInputBehaviorInPlayMode;
            var inputTarget = host.WorldCamera.targetTexture;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            host.WorldCamera.targetTexture = uiTarget;
            var mouse = InputSystem.AddDevice<Mouse>("DrainageQA");
            try
            {
                var screen = host.WorldCamera.WorldToScreenPoint(host.Coordinates.GetCellCenterWorld(new CellCoord(4, 2)));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = screen }.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
                for (int i = 0; i < 3; i++) yield return null;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = screen });
                for (int i = 0; i < 3; i++) yield return null;
            }
            finally
            {
                InputSystem.RemoveDevice(mouse); host.WorldCamera.targetTexture = inputTarget;
                InputSystem.settings.backgroundBehavior = backgroundInput;
                InputSystem.settings.editorInputBehaviorInPlayMode = editorInput;
            }
            for (int i = 0; i < 8; i++) yield return null;
            SaveDemoGame("drainage-selected.png");
            if (root.Q<Button>("facility-tab-drainage") is Button drainageTab)
            {
                CheckFacilityOverview(root);
                LocalMapGesture(drainageTab, drainageTab.worldBound.center, drainageTab.worldBound.center);
                for(int i=0;i<8;i++) yield return null;
                Assert.That(root.Q("facility-page-drainage").Contains(root.Q("drainage-settings")), Is.True);
                Assert.That(root.Q("drainage-apply").worldBound.height, Is.GreaterThan(0));
            }
            Assert.That(root.Q("drainage-settings").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex), "Selected cell: " + host.Selection.SelectedCell);
            root.Q<DoubleField>("drainage-start").value = 100;
            root.Q<DoubleField>("drainage-stop").value = 99.9;
            SelectTool("drainage-apply", false);
            Assert.That(Read().Drainage.Value.StartDepth, Is.EqualTo(1));
            Assert.That(Read().Drainage.Value.StopDepth, Is.EqualTo(.999).Within(1e-12));
            for (int i = 0; i < 3; i++) yield return null;
            SaveDemoGame("drainage-level-inputs.png");
            root.Q<DoubleField>("drainage-start").value = 65;
            root.Q<DoubleField>("drainage-stop").value = 20;
            SelectTool("drainage-apply", false);
            Assert.That(Read().Drainage.Value.StartDepth, Is.EqualTo(.65));
            for (int i = 0; i < 3; i++) yield return null;
            SaveDemoGame("drainage-settings.png"); root.Q("toolbar").style.display = DisplayStyle.None;

            var camera = host.WorldCamera; var previous = camera.targetTexture;
            var target = new RenderTexture(960, 420, 24) { filterMode = FilterMode.Point }; target.Create();
            var pixels = new Texture2D(960, 420, TextureFormat.RGB24, false);
            var frames = new List<byte[]>(); var stamps = new List<double>(); var rows = new List<string>();
            string folder = EvidencePath("drainage-frames"); Directory.CreateDirectory(folder);
            camera.targetTexture = target; camera.aspect = 960f / 420;
            camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(9.5f, 2.5f, -10));
            camera.orthographicSize = 4.3f;
            double elapsed = 0; bool cut = false, reconnected = false, restored = false, stopped = false, restarted = false;
            int outageWater = 0; bool sawOutlet = false;
            var air = new EnvironmentStepInputs(20, 70);
            double last = Time.realtimeSinceStartupAsDouble;
            try
            {
                while (elapsed < 24)
                {
                    double now = Time.realtimeSinceStartupAsDouble;
                    double delta = now - last; last = now;
                    if (!cut && elapsed >= 1.5)
                    {
                        Assert.That(host.World.TryRemove("power", out _, out var why), Is.True, why.ToString());
                        cut = true; outageWater = host.World.Liquids.UnitsAt(intake);
                    }
                    if (cut && !reconnected && elapsed >= 5.5)
                    {
                        Assert.That(host.World.Liquids.UnitsAt(intake), Is.GreaterThan(outageWater), "Water must rise during power loss.");
                        Assert.That(Read().Drainage.Value.PowerFraction, Is.Zero);
                        Place("power", "generator", 3); reconnected = true;
                    }
                    host.World.Tick(delta, air); elapsed += delta;
                    var pump = Read();
                    if (reconnected && !restored && pump.Drainage.Value.Calling && pump.Drainage.Value.Depth > .2 && pump.Drainage.Value.Depth < .65)
                    {
                        var save = GridWorldPersistence.Capture(host.World);
                        long total = Total();
                        File.WriteAllText(EvidencePath("drainage-mid-run.json"), JsonUtility.ToJson(save, true));
                        Assert.That(GridWorldPersistence.TryRestoreForSceneReload(save, host.World, out var loaded, out var why), Is.True, why);
                        host.ReplaceWorld(loaded, host.Coordinates); world = loaded;
                        Assert.That(Total(), Is.EqualTo(total)); Assert.That(Read().Drainage.Value.Calling, Is.True);
                        restored = true;
                    }
                    pump = Read();
                    if (restored && !pump.Drainage.Value.Calling) stopped = true;
                    if (stopped && pump.Drainage.Value.Calling) restarted = true;
                    int discharged = Enumerable.Range(13, 3).Sum(x => host.World.Liquids.UnitsAt(new CellCoord(x, 1)));
                    sawOutlet |= discharged > 0;
                    rows.Add(string.Join("\t", frames.Count, elapsed.ToString("R", CultureInfo.InvariantCulture),
                        pump.Drainage.Value.Depth.ToString("R", CultureInfo.InvariantCulture), pump.FluidUnits, discharged, Total(), pump.Drainage.Value.Calling,
                        pump.Drainage.Value.PowerFraction, restored));
                    yield return null;
                    camera.Render(); var prior = RenderTexture.active; RenderTexture.active = target;
                    try { pixels.ReadPixels(new Rect(0, 0, 960, 420), 0, 0, false); }
                    finally { RenderTexture.active = prior; }
                    frames.Add(pixels.GetRawTextureData<byte>().ToArray()); stamps.Add(Time.realtimeSinceStartupAsDouble);
                    double next = Time.realtimeSinceStartupAsDouble + .04;
                    while (Time.realtimeSinceStartupAsDouble < next) { EditorApplication.QueuePlayerLoopUpdate(); yield return null; }
                }
                Assert.That(sawOutlet && reconnected && restored && stopped && restarted, Is.True,
                    $"outlet={sawOutlet},power={reconnected},restore={restored},stop={stopped},restart={restarted}");
                File.WriteAllText(EvidencePath("drainage-play.txt"), "PASS actual selected-facility level command, terrain-to-tank-to-seven-pipes-to-terrain transfer, rising water during power loss, restart, full-world mid-band restore, automatic stop/restart.\nControlled layout, finite 80 initial units + authored source 5/s; original simulation and procedural view, actual elapsed game time at 1x.\n");
            }
            finally
            {
                camera.targetTexture = previous; host.SetSimulationSpeed(0);
                for (int i = 0; i < frames.Count; i++) { pixels.LoadRawTextureData(frames[i]); File.WriteAllBytes(Path.Combine(folder, i.ToString("D4") + ".png"), pixels.EncodeToPNG()); }
                File.WriteAllLines(Path.Combine(folder, "timestamps.txt"), stamps.Select(t => t.ToString("R", CultureInfo.InvariantCulture)));
                File.WriteAllLines(EvidencePath("drainage-trace.tsv"), new[] { "frame\tseconds\tdepth\tpumpTank\tdischarged\ttotal\tcalling\tpower\trestored" }.Concat(rows));
                UnityEngine.Object.DestroyImmediate(pixels); target.Release(); UnityEngine.Object.DestroyImmediate(target);
            }
            void Place(string id, string definition, int x) => Assert.That(world.Facilities.TryPlaceForSetup(id, definition, new CellCoord(x, 2), 0, out var why), Is.True, why);
            DungeonStory.World.Industry.FacilitySnapshot Read() { Assert.That(host.World.Facilities.TryGetSnapshot("drain", out var n), Is.True); return n; }
            long Total() => host.World.Liquids.TotalUnits + host.World.Facilities.Snapshots.Sum(n => (long)n.FluidUnits);
        }
    }
}
