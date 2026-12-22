using System.Collections;
using System.IO;
using System.Linq;
using DungeonStory.World.Industry;
using DungeonStory.World.Persistence;
using DungeonStory.World.Residents;
using DungeonStory.World.Runtime;
using DungeonStory.World.Spatial;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;
using DungeonStory.World.Presentation;

namespace DungeonStory.World.Editor
{
    public static partial class GridSandboxVerification
    {
        private static bool FrameProof => System.Environment.GetEnvironmentVariable("DUNGEONSTORY_FRAME_CAPTURE") == "1";

        private static void CheckBuildStats(VisualElement details)
        {
            var labels = details.Query<Label>(className: "build-stat-name").ToList();
            Assert.That(labels.Select(label => label.text), Is.EqualTo(new[] { "내구도", "작업량", "가연성" }));
            var values = details.Query<Label>(className: "build-stat-value").ToList();
            Assert.That(values.Count, Is.EqualTo(labels.Count));
            foreach (var value in values)
            {
                Assert.That(value.text, Is.Not.Empty);
                Assert.That(value.text, Does.Not.Contain("초"));
            }
            Assert.That(values[1].parent.tooltip, Is.EqualTo($"기본 작업 속도 기준 {values[1].text}초"));
        }

        private static IEnumerable CaptureBuildMaterials(VisualElement root, TextWriter log, string core)
        {
            var world = host.World;
            var camera = host.WorldCamera;
            var previous = camera.targetTexture;
            var input = InputSystem.settings.editorInputBehaviorInPlayMode;
            var background = InputSystem.settings.backgroundBehavior;
            InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            var mouse = InputSystem.AddDevice<Mouse>("BuildFrameQA");
            var keys = InputSystem.AddDevice<Keyboard>("BuildFrameKeys");
            var scroll = root.Q<ScrollView>("build-scroll");
            var options = root.Q("build-materials");
            string Bill() => string.Join(" + ", root.Q("build-bill").Query<Label>(className: "cost-label").ToList().Select(l => l.text));
            IEnumerable HoverStat(Label reading)
            {
                var point = reading.worldBound.center;
                var target = root.panel.Pick(point);
                Assert.That(target, Is.SameAs(reading.pickingMode == PickingMode.Ignore ? reading.parent : reading));
                using (var hover = PointerOverEvent.GetPooled(new Event { type = EventType.MouseMove, mousePosition = point }))
                {
                    hover.target = target;
                    target.SendEvent(hover);
                }
                foreach (var f in DemoRunFrames(6)) yield return f;
            }
            void CheckDetailOrder()
            {
                var titleBounds = options.Q("build-detail-toggle").worldBound;
                var description = options.Q("build-description").worldBound;
                var facts = options.Q("build-stats").worldBound;
                Assert.That(description.height, Is.GreaterThan(0f));
                Assert.That(titleBounds.yMax, Is.LessThanOrEqualTo(description.yMin));
                Assert.That(description.yMax, Is.LessThanOrEqualTo(facts.yMin));
            }
            Vector2 Point(CellCoord cell) => camera.WorldToScreenPoint(host.Coordinates.CellToWorld.MultiplyPoint3x4(
                new Vector3(cell.X + .5f, cell.Y + .5f, 0)));
            IEnumerable Rotate()
            {
                InputSystem.QueueStateEvent(keys, new KeyboardState(Key.R));
                foreach (var f in DemoRunFrames(4)) yield return f;
                InputSystem.QueueStateEvent(keys, new KeyboardState());
                foreach (var f in DemoRunFrames(3)) yield return f;
            }
            IEnumerable Hover(CellCoord target, bool allowed, string shot)
            {
                InputSystem.QueueStateEvent(mouse, new MouseState { position = Point(target) });
                foreach (var f in DemoRunFrames(5)) yield return f;
                var layer = root.Q("build-placement");
                var sprite = layer.Q<UnityEngine.UIElements.Image>("build-ghost-body");
                if (sprite.sprite == null) sprite = layer.Q<UnityEngine.UIElements.Image>("build-ghost-front");
                var color = sprite.tintColor;
                log.WriteLine($"placement {target} allowed={allowed} {layer.resolvedStyle.display} {sprite.worldBound} tint={color}");
                SaveDemoGame("placement-" + shot + ".png");
                Assert.That(layer.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(sprite.sprite, Is.Not.Null);
                Assert.That(sprite.worldBound.width, Is.GreaterThan(0));
                Assert.That(allowed ? color.g > color.r : color.r > color.g, Is.True);
            }
            IEnumerable Choose(string id)
            {
                string category = id == "bed" ? "생활" : "생산";
                Click(root.Q("build-categories").Children().OfType<Button>().Single(b => b.text == category));
                foreach (var f in DemoRunFrames(5)) yield return f;
                var tile = root.Q<Button>("build-" + id);
                Assert.That(tile != null && tile.enabledInHierarchy, Is.True, id + " unlocked");
                scroll.ScrollTo(tile);
                foreach (var f in DemoRunFrames(5)) yield return f;
                Click(tile);
                foreach (var f in DemoRunFrames(6)) yield return f;
                scroll.ScrollTo(tile);
                foreach (var f in DemoRunFrames(4)) yield return f;
            }
            void Click(Button button)
            {
                var at = button.worldBound.center;
                var picked = root.panel.Pick(at);
                if (picked != button && !button.Contains(picked))
                {
                    SaveDemoGame("miss-" + button.name + ".png");
                    for (VisualElement element = button; element != null; element = element.parent)
                        log.WriteLine($"desired {element.name} {element.worldBound} {element.resolvedStyle.display}");
                    for (var hit = picked; hit != null; hit = hit.parent)
                        log.WriteLine($"hit {hit.name} {hit.worldBound}");
                }
                Assert.That(picked == button || button.Contains(picked), Is.True, $"{button.name} at {at} hit {picked?.name}");
                LocalMapGesture(button, at, at);
            }
            IEnumerable Material(string key, string shot)
            {
                Click(root.Q<Button>("build-frame-trigger"));
                foreach (var f in DemoRunFrames(4)) yield return f;
                if (shot == "material-wood") SaveDemoGame("material-comparison.png");
                var button = options.Q<Button>("frame-" + key);
                Click(button);
                foreach (var f in DemoRunFrames(8)) yield return f;
                Assert.That(button.ClassListContains("frame-selected"), Is.True);
                var stats = options.Q("build-stats");
                CheckBuildStats(stats);
                var values = stats.Query<Label>(className: "build-stat-value").ToList();
                log.WriteLine($"frame {options.worldBound} {Bill()} {string.Join(" ", values.Select(r => r.text))}");
                SaveDemoGame(shot + ".png");
                var viewport = root.worldBound;
                Assert.That(stats.worldBound.yMax, Is.LessThanOrEqualTo(viewport.yMax + 1));
            }
            try
            {
                camera.targetTexture = uiTarget;
                Assert.That(host.SimulationSpeed, Is.Zero);
                var definitions = world.Facilities.Definitions;
                log.WriteLine($"frame-enabled {definitions.Count(d => d.FrameMaterialId != null)} / {definitions.Count}");
                var cutter = definitions.Single(d => d.Id == "stonecutter");
                Assert.That(cutter.TrySelectMaterial("stone", out var masonry), Is.True);
                Assert.That(masonry.Construction.Quantity("stone"), Is.EqualTo(10));
                Assert.That(masonry.Construction.Items.Count, Is.EqualTo(1));
                Assert.That(cutter.TrySelectMaterial("ingot", out var iron), Is.True);
                Assert.That(iron.Construction.Quantity("ingot"), Is.EqualTo(6));
                Assert.That(iron.Construction.Quantity("stone"), Is.EqualTo(4));
                Assert.That(iron.Construction.Quantity("wood"), Is.Zero);
                Assert.That(iron.Construction.Seconds, Is.GreaterThan(masonry.Construction.Seconds));
                Assert.That(masonry.Durability.Capacity, Is.GreaterThan(cutter.Durability.Capacity));
                Assert.That(iron.Durability.Capacity, Is.GreaterThan(masonry.Durability.Capacity));
                Assert.That(cutter.Combustion != null && iron.Combustion == null && masonry.Combustion == null, Is.True);
                Assert.That(definitions.Single(d => d.Id == "room-cooler").TrySelectMaterial("ingot", out var cooler), Is.True);
                Assert.That(cooler.Construction.Quantity("wood"), Is.EqualTo(1));
                Assert.That(cooler.Combustion, Is.Not.Null);
                Assert.That(definitions.Single(d => d.Id == "wire").TrySelectMaterial("wood", out _), Is.False);
                foreach (var person in world.Construction.Workforce.WorkerSnapshots.Where(w => world.Residents.TryRead(w.Id, out _)))
                {
                    Assert.That(world.Residents.TrySetSchedule(person.Id, 0, 24, ResidentScheduleSlot.Work), Is.True);
                    foreach (string kind in new[] { ResidentWorkKinds.Hauling, ResidentWorkKinds.Construction, ResidentWorkKinds.Research, ResidentWorkKinds.Production })
                        Assert.That(world.Residents.TrySetWorkPriority(person.Id, kind, 1), Is.True);
                }
                Assert.That(world.Research.TryQueueAt("research:core-shelter", core, out var unlockReason), Is.True, unlockReason);
                for (int i = 0; i < 1500 && !world.Facilities.IsConstructionUnlocked("stonecutter") && !world.DemoEnded; i++)
                {
                    world.Tick(.2, host.EnvironmentInputs);
                    if (i % 40 == 0) yield return null;
                }
                Assert.That(world.Facilities.IsConstructionUnlocked("stonecutter"), Is.True);
                foreach (var f in DemoRunFrames(10)) yield return f;
                DemoRunClick(root, "facility-panel");
                foreach (var f in DemoRunFrames(9)) yield return f;
                foreach (var f in Choose("stonecutter")) yield return f;
                Click(root.Q("build-categories").Children().OfType<Button>().Single(b => b.text == "전체"));
                foreach (var f in DemoRunFrames(5)) yield return f;
                scroll.ScrollTo(root.Q<Button>("build-stonecutter"));
                foreach (var f in DemoRunFrames(5)) yield return f;
                Assert.That(root.Q("build-details").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                var rail = root.Q("build-rail");
                log.WriteLine($"HUD {root.worldBound}, rail {rail.worldBound}, grid {scroll.worldBound}, time {root.Q("time-controls").worldBound}");
                Assert.That(rail.worldBound.xMax, Is.LessThanOrEqualTo(scroll.worldBound.xMin + 1));
                Assert.That(scroll.worldBound.xMax, Is.LessThanOrEqualTo(root.Q("time-controls").worldBound.xMin));
                Assert.That(scroll.worldBound.yMax, Is.EqualTo(rail.worldBound.yMax).Within(1));
                Assert.That(scroll.worldBound.yMax, Is.EqualTo(root.Q("toolbar").worldBound.yMin).Within(2));
                var visible = root.Q("build-tiles").Children().Where(cell => cell.resolvedStyle.display != DisplayStyle.None
                    && scroll.contentViewport.worldBound.Contains(cell.worldBound.center)).ToArray();
                log.WriteLine($"Visible tiles {visible.Length}, {string.Join(", ", visible.Select(c => c.Q<Label>(className: "build-caption").text))}");
                if (scroll.contentViewport.worldBound.width >= 820 && root.Q("build-tiles").Children().Count(c => c.resolvedStyle.display != DisplayStyle.None) >= 20)
                {
                    Assert.That(visible.Length, Is.EqualTo(20));
                    Assert.That(visible.Take(10).All(c => Mathf.Abs(c.worldBound.y - visible[0].worldBound.y) < 1), Is.True);
                    Assert.That(visible.Skip(10).All(c => c.worldBound.yMin >= visible[0].worldBound.yMax - 1), Is.True);
                }
                foreach (var d in definitions)
                {
                    var tile = root.Q<Button>("build-" + d.Id);
                    if (tile != null) Assert.That(tile.parent.resolvedStyle.display != DisplayStyle.None && tile.resolvedStyle.display != DisplayStyle.None,
                        Is.EqualTo(world.Facilities.IsConstructionUnlocked(d.Id)), d.Id);
                }
                SaveDemoGame("material-menu.png");
                Click(root.Q<Button>("build-detail-toggle"));
                foreach (var f in DemoRunFrames(6)) yield return f;
                Assert.That(root.Q("build-details").resolvedStyle.display, Is.Not.EqualTo(DisplayStyle.None));
                var stats = options.Q("build-stats");
                CheckBuildStats(stats);
                var readings = stats.Query<Label>(className: "build-stat-value").ToList();
                Assert.That(root.Q<Label>(className: "build-purpose").text, Does.Contain("다듬은 석재"));
                CheckDetailOrder();
                Assert.That(root.Q("build-actions"), Is.Null);
                foreach (var tool in new[] { "facility-rotate", "facility-preview", "facility-place" })
                    Assert.That(root.Q<Button>(tool).resolvedStyle.display, Is.EqualTo(DisplayStyle.None), tool);
                SaveDemoGame("material-expanded.png");
                Click(root.Q<Button>("build-quick-stonecutter"));
                foreach (var f in DemoRunFrames(5)) yield return f;
                SaveDemoGame("material-quick-menu.png");
                Click(root.Q<Button>("quick-frame-ingot"));
                foreach (var f in DemoRunFrames(6)) yield return f;
                Assert.That(Bill(), Does.Contain("철괴 6").And.Contain("돌 4"));
                Assert.That(readings[0].text, Is.EqualTo(iron.Durability.Capacity.ToString("0.#")));
                Assert.That(readings[1].text, Is.EqualTo(iron.Construction.Seconds.ToString("0.##")));
                var hint = root.Q<Label>("hud-icon-tip");
                foreach (var f in HoverStat(readings[1])) yield return f;
                SaveDemoGame("material-work-hint.png");
                Assert.That(hint.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(hint.text, Is.EqualTo($"기본 작업 속도 기준 {readings[1].text}초"));
                Assert.That(hint.worldBound.yMax, Is.LessThanOrEqualTo(options.worldBound.yMin));
                foreach (var f in HoverStat(readings[0])) yield return f;
                Assert.That(hint.resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Click(root.Q<Button>("build-frame-trigger"));
                foreach (var f in DemoRunFrames(4)) yield return f;
                var comparison = root.Q("build-frame-options");
                Assert.That(comparison.Q(className: "frame-header").Query<Label>().ToList().Select(label => label.text), Does.Contain("작업량"));
                var amount = comparison.Q<Button>("frame-ingot").Q<Label>(className: "hud-hint");
                Assert.That(amount.text, Is.EqualTo(readings[1].text));
                Assert.That(amount.tooltip, Is.EqualTo(readings[1].parent.tooltip));
                foreach (var f in HoverStat(amount)) yield return f;
                Assert.That(hint.resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                Assert.That(hint.text, Is.EqualTo(amount.tooltip));
                Assert.That(hint.worldBound.yMax, Is.LessThanOrEqualTo(comparison.worldBound.yMin));
                using (var leave = PointerOutEvent.GetPooled()) { leave.target = amount; amount.SendEvent(leave); }
                log.WriteLine("PASS work units in details and material comparison, base seconds only on hover");
                InputSystem.QueueStateEvent(keys, new KeyboardState(Key.Escape));
                foreach (var f in DemoRunFrames(4)) yield return f;
                InputSystem.QueueStateEvent(keys, new KeyboardState());
                foreach (var f in DemoRunFrames(3)) yield return f;
                Assert.That(root.Q("build-frame-options").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q("build-details").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                var rightState = new MouseState { position = camera.pixelRect.center };
                InputSystem.QueueStateEvent(mouse, rightState.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Right));
                foreach (var f in DemoRunFrames(4)) yield return f;
                InputSystem.QueueStateEvent(mouse, rightState);
                foreach (var f in DemoRunFrames(3)) yield return f;
                Assert.That(root.Q("build-details").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                Assert.That(root.Q("build-dock").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                SaveDemoGame("material-summary.png");
                Click(root.Q<Button>("build-detail-toggle"));
                foreach (var f in DemoRunFrames(4)) yield return f;
                log.WriteLine("PASS Escape closes comparison, right click closes details and keeps placement");
                float zoom = camera.orthographicSize;
                var center = camera.pixelRect.center;
                InputSystem.QueueStateEvent(keys, new KeyboardState(Key.LeftShift));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = center, scroll = new Vector2(0, 120) });
                foreach (var f in DemoRunFrames(4)) yield return f;
                Assert.That(Bill(), Does.Not.Contain("철괴"));
                Assert.That(camera.orthographicSize, Is.EqualTo(zoom).Within(.001f));
                InputSystem.QueueStateEvent(mouse, new MouseState { position = center, scroll = new Vector2(0, -120) });
                foreach (var f in DemoRunFrames(4)) yield return f;
                Assert.That(Bill(), Does.Contain("철괴 6"));
                InputSystem.QueueStateEvent(keys, new KeyboardState());
                foreach (var f in DemoRunFrames(4)) yield return f;
                log.WriteLine("PASS quick choice and Shift+wheel material switching without camera zoom");
                foreach (var f in Material("wood", "material-wood")) yield return f;
                foreach (var f in Material("ingot", "material-machine")) yield return f;
                Assert.That(Bill(), Does.Contain("철괴 6").And.Contain("돌 4"));
                var plots = Enumerable.Range(60, 9).Select(x => new CellCoord(x, 24)).OrderBy(c => Mathf.Abs(c.X - 63)).ToArray();
                var free = plots.OrderBy(c => c.X).First(c => world.Construction.CanStart("check-cutter", cutter.Id, c, 0, "ingot", out _));
                var blocked = new CellCoord(free.X, free.Y + 2);
                Assert.That(world.Construction.CanStart("check-cutter", cutter.Id, blocked, 0, "ingot", out _), Is.False);
                int sites = world.Construction.SiteSnapshots.Count;
                foreach (var f in Hover(free, true, "allowed")) yield return f;
                foreach (var f in Rotate()) yield return f;
                foreach (var f in Hover(free, world.Construction.CanStart("check-cutter", cutter.Id, free, 1, "ingot", out _), "rotated")) yield return f;
                for (int turn = 0; turn < 3; turn++) foreach (var f in Rotate()) yield return f;
                foreach (var f in Hover(blocked, false, "blocked")) yield return f;
                var invalid = new MouseState { position = Point(blocked) };
                InputSystem.QueueStateEvent(mouse, invalid.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
                foreach (var f in DemoRunFrames(3)) yield return f;
                InputSystem.QueueStateEvent(mouse, invalid);
                foreach (var f in DemoRunFrames(4)) yield return f;
                Assert.That(world.Construction.SiteSnapshots.Count, Is.EqualTo(sites));
                Assert.That(root.Q("build-placement").resolvedStyle.display, Is.EqualTo(DisplayStyle.Flex));
                var hud = root.Q<Button>("build-stonecutter").worldBound.center;
                float scale = camera.pixelWidth / root.worldBound.width;
                InputSystem.QueueStateEvent(mouse, new MouseState { position = new Vector2(hud.x * scale, camera.pixelHeight - hud.y * scale) });
                foreach (var f in DemoRunFrames(4)) yield return f;
                Assert.That(root.Q("build-placement").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                log.WriteLine("PASS allowed/blocked tint, invalid click creates no site, hidden over construction HUD");
                foreach (var f in Material("stone", "material-merged")) yield return f;
                Assert.That(Bill(), Is.EqualTo("돌 10"));
                Assert.That(root.Q<Label>(className: "cost-included").text, Does.Contain("4"));
                foreach (var f in Choose("bed")) yield return f;
                Assert.That(readings[2].text, Is.EqualTo("가연"));
                foreach (var f in Material("stone", "material-bed")) yield return f;
                CheckDetailOrder();
                log.WriteLine("PASS facility name above description and stats for stonecutter and bed");
                foreach (var f in Choose("stonecutter")) yield return f;
                Assert.That(Bill(), Is.EqualTo("돌 10"));
                foreach (var f in Choose("bed")) yield return f;
                Assert.That(Bill(), Is.EqualTo("돌 2"));
                string expectedWork = readings[1].text;
                var cell = plots.First(c => world.Facilities.TryPlaceForSetup("wood-check", "bed", c, 0, out _));
                CheckMaterialSave("wood-check", log);
                Assert.That(world.TryRemove("wood-check", out _, out var failure), Is.True, failure.ToString());
                Assert.That(world.Construction.CanStart("build-test", "bed", cell, 0, "stone", out var reasonForSite), Is.True, reasonForSite);
                Assert.That(world.Construction.TryStart("build-test", "bed", cell, 0, "bad-item", out _), Is.False);
                Assert.That(world.Construction.CanStart("check-rotation", "bed", cell, 2, "stone", out _), Is.True);
                InputSystem.QueueStateEvent(mouse, new MouseState { position = Point(cell) });
                foreach (var f in Rotate()) yield return f;
                foreach (var f in Hover(cell, world.Construction.CanStart("check-bed", "bed", cell, 1, "stone", out _), "bed-up")) yield return f;
                foreach (var f in Rotate()) yield return f;
                foreach (var f in Hover(cell, true, "bed-left")) yield return f;
                var state = new MouseState { position = Point(cell) };
                InputSystem.QueueStateEvent(mouse, state.WithButton(UnityEngine.InputSystem.LowLevel.MouseButton.Left));
                foreach (var f in DemoRunFrames(5)) yield return f;
                InputSystem.QueueStateEvent(mouse, state);
                foreach (var f in DemoRunFrames(9)) yield return f;
                SaveDemoGame("material-site.png");
                Assert.That(root.Q<Foldout>("construction-options").value, Is.False);
                Assert.That(root.Q("build-placement").resolvedStyle.display, Is.EqualTo(DisplayStyle.None));
                var site = world.Construction.SiteSnapshots.Single(s => s.Cell == cell);
                var heading = root.Q<Label>("selection-summary");
                var siteFacts = root.Q<Label>("selection-facts");
                Assert.That(heading.text, Is.EqualTo("침대"));
                Assert.That(siteFacts.text, Does.Contain("재질  돌"));
                string required = site.WorkRequired.ToString("0.##");
                Assert.That(expectedWork, Is.EqualTo(required));
                Assert.That(siteFacts.text, Does.Contain($"시공  0 / {required}"));
                Assert.That(site.Rotation, Is.EqualTo(2));
                log.WriteLine("PASS two R presses start a left-facing stone bed and remove the ghost");
                string id = site.Id;
                Assert.That(((FacilityDefinition)site.Definition).FrameMaterialId, Is.EqualTo("stone"));
                Assert.That(site.RemainingNeed("stone"), Is.EqualTo(2));
                var pending = CaptureFrames(world);
                var entry = pending.construction.sites.Single(s => s.id == id);
                entry.frameMaterial = "bad-item";
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(pending, world, out _, out _), Is.False);
                entry.frameMaterial = "stone";
                var cancelled = Load(pending);
                Assert.That(cancelled.Construction.SiteSnapshots.Single(s => s.Id == id).RemainingNeed("stone"), Is.EqualTo(2));
                Assert.That(cancelled.Construction.TryCancel(id, out var cancelReason), Is.True, cancelReason);
                Assert.That(cancelled.Construction.SiteSnapshots.Any(s => s.Id == id), Is.False);
                log.WriteLine("PASS selected frame on clicked site, merged and fixed bills, invalid selection and site save");
                foreach (var key in new[] { "wood", "ingot" })
                {
                    string name = "frame-" + key;
                    var plot = plots.First(c => world.Construction.CanStart(name, "bed", c, 0, key, out _));
                    Assert.That(world.Construction.TryStart(name, "bed", plot, 0, key, out var reason), Is.True, reason);
                    Assert.That(world.Facilities.TryDepositItem(core, key, 2), Is.True);
                }
                Assert.That(world.Facilities.TryDepositItem(core, "stone", 2), Is.True);
                foreach (var pendingSite in world.Construction.SiteSnapshots)
                {
                    var shape = pendingSite.Definition.ShapeAt(pendingSite.Rotation);
                    for (int i = 0; i < shape.Count; i++)
                    {
                        var offset = shape.GetOffset(i);
                        var at = new CellCoord(pendingSite.Cell.X + offset.X, pendingSite.Cell.Y + offset.Y);
                        if (!world.Construction.Ground.TryReadNode(at, out var node) || node.OrderedUnits <= 0) continue;
                        Assert.That(pendingSite.WorkDone, Is.Zero);
                        log.WriteLine($"Plan {pendingSite.Id} awaits clearance of {node.DefinitionId} at {at}, ordered {node.OrderedUnits}");
                    }
                }
                foreach (var f in DemoRunFrames(6)) yield return f;
                SaveDemoGame("material-plans.png");
                var planPosition = camera.transform.position;
                float planZoom = camera.orthographicSize;
                var rightmost = world.Construction.SiteSnapshots.OrderByDescending(s => s.Cell.X).First();
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(
                    new Vector3(rightmost.Cell.X + 1.5f, rightmost.Cell.Y + 1, -10));
                camera.orthographicSize = 3.75f;
                foreach (var f in DemoRunFrames(6)) yield return f;
                SaveDemoGame("material-plan-close.png");
                camera.orthographicSize = planZoom;
                camera.transform.position = planPosition;
                foreach (var f in DemoRunFrames(5)) yield return f;
                bool sawProgress = false;
                for (int i = 0; i < 900 && world.Construction.SiteSnapshots.Count != 0; i++)
                {
                    world.Tick(.2, host.EnvironmentInputs);
                    var active = sawProgress ? default : world.Construction.SiteSnapshots.FirstOrDefault(s => s.Id == id);
                    if (active.WorkDone > 0 && active.WorkDone < active.WorkRequired)
                    {
                        float refresh = Time.unscaledTime + .25f;
                        while (Time.unscaledTime < refresh) yield return null;
                        foreach (var f in DemoRunFrames(3)) yield return f;
                        SaveDemoGame("material-work-progress.png");
                        Assert.That(siteFacts.text, Does.Contain($"시공  {active.WorkDone:0.##} / {required}"));
                        log.WriteLine($"PASS active site work in inspector: {siteFacts.text}");
                        sawProgress = true;
                        host.GetComponent<GridSandboxTools>().DismissFacilityPanel();
                    }
                    if (i % 24 == 0) yield return null;
                }
                Assert.That(sawProgress, Is.True);
                foreach (var f in DemoRunFrames(14)) yield return f;
                camera.orthographicSize = 5.1f;
                camera.transform.position = host.Coordinates.CellToWorld.MultiplyPoint3x4(new Vector3(cell.X + 2.1f, 25, -10));
                foreach (var f in DemoRunFrames(8)) yield return f;
                SaveDemoGame("material-finished.png");
                var built = CaptureFrames(world);
                var loaded = Load(built);
                foreach (string name in new[] { "frame-wood", id, "frame-ingot" })
                {
                    Assert.That(loaded.Facilities.TryGetSnapshot(name, out var facility), Is.True, name);
                    var key = name == id ? "stone" : name.Substring(6);
                    log.WriteLine($"finished {key} {facility.Cell} {facility.Durability}");
                    Assert.That(facility.Definition.FrameMaterialId, Is.EqualTo(key));
                    Assert.That(facility.Durability, Is.EqualTo(facility.Definition.Durability.Capacity));
                    Assert.That(loaded.Fire.TryRead(name, out _), Is.EqualTo(key == "wood"));
                }
                var row = built.industry.facilities.Single(s => s.id == id);
                row.frameMaterial = null;
                Assert.That(GridWorldPersistence.TryRestoreForSceneReload(built, world, out _, out _), Is.False);
                row.frameMaterial = "stone";
                row.durability /= 2;
                var broken = Load(built);
                Assert.That(broken.Construction.TryRequestRepair(id, out var repairError), Is.True, repairError);
                var repaired = Load(CaptureFrames(broken));
                var repair = repaired.Construction.SiteSnapshots.Single(s => s.Id == id);
                Assert.That(((FacilityDefinition)repair.Definition).FrameMaterialId, Is.EqualTo("stone"));
                Assert.That(repair.RemainingNeed("stone"), Is.EqualTo(1));
                Assert.That(repaired.Facilities.TryDepositItem(core, "stone", 1), Is.True);
                for (int i = 0; i < 600 && repaired.Construction.SiteSnapshots.Any(s => s.Id == id); i++)
                    repaired.Tick(.2, host.EnvironmentInputs);
                Assert.That(repaired.Facilities.TryGetSnapshot(id, out var fixedBed), Is.True);
                Assert.That(fixedBed.Durability, Is.EqualTo(fixedBed.Definition.Durability.Capacity));
                log.WriteLine("PASS resident construction of all three materials, fuel, load, missing material rejection, repair load and work");

                // Use the cancelled copy so the machine has an empty plot and no starting materials.
                const string machineId = "frame-machine";
                var location = plots.First(c => cancelled.Construction.CanStart(machineId, cutter.Id, c, 0, "ingot", out _));
                Assert.That(cancelled.Construction.TryStart(machineId, cutter.Id, location, 0, "ingot", out var machineReason), Is.True, machineReason);
                var machine = Load(CaptureFrames(cancelled));
                var machineSite = machine.Construction.SiteSnapshots.Single(s => s.Id == machineId);
                Assert.That(machineSite.RemainingNeed("ingot"), Is.EqualTo(6));
                Assert.That(machineSite.RemainingNeed("stone"), Is.EqualTo(4));
                Assert.That(machine.Facilities.TryDepositItem(core, "ingot", 6), Is.True);
                Assert.That(machine.Facilities.TryDepositItem(core, "stone", 4), Is.True);
                for (int i = 0; i < 1200 && !machine.Facilities.Contains(machineId); i++)
                {
                    machine.Tick(.2, host.EnvironmentInputs);
                    if (i % 40 == 0) yield return null;
                }
                var restoredMachine = Load(CaptureFrames(machine));
                Assert.That(restoredMachine.Facilities.TryGetSnapshot(machineId, out var finished), Is.True);
                Assert.That(finished.Definition.FrameMaterialId, Is.EqualTo("ingot"));
                Assert.That(finished.Durability, Is.EqualTo(iron.Durability.Capacity));
                Assert.That(restoredMachine.Facilities.TryGetSnapshot(core, out var stock), Is.True);
                Assert.That(stock.Inventory.Count("ingot") + stock.Inventory.Count("stone"), Is.Zero);
                var recipe = finished.Definition.ProductionOptions.Single(r => r.Key == "cut-stone");
                Assert.That(recipe.UnitsPerBatch, Is.EqualTo(2));
                Assert.That(restoredMachine.Facilities.TryQueueProduction(machineId, recipe.Key, 1), Is.False);
                Assert.That(restoredMachine.Facilities.TryQueueProduction(machineId, recipe.Key, recipe.UnitsPerBatch), Is.True);
                Assert.That(restoredMachine.Facilities.TryDepositItem(core, "stone", 2), Is.True);
                Assert.That(restoredMachine.Facilities.TryRequestStock(core, recipe.Product, recipe.UnitsPerBatch), Is.True);
                for (int i = 0; i < 1500 && !restoredMachine.DemoEnded; i++)
                {
                    restoredMachine.Tick(.2, host.EnvironmentInputs);
                    if (restoredMachine.Facilities.TryGetSnapshot(core, out stock) && stock.Inventory.Count(recipe.Product) == recipe.UnitsPerBatch) break;
                    if (i % 40 == 0) yield return null;
                }
                Assert.That(stock.Inventory.Count(recipe.Product), Is.EqualTo(2));
                log.WriteLine($"PASS cancel, reload, cutter uses 6 ingots + 4 stone, durability {finished.Durability}, 2 dressed stone delivered");

                GridWorld Load(GridWorldSaveData data)
                {
                    Assert.That(GridWorldPersistence.TryRestoreForSceneReload(data, world, out var restored, out var reason), Is.True, reason);
                    return restored;
                }
            }
            finally
            {
                camera.targetTexture = previous;
                InputSystem.RemoveDevice(mouse);
                InputSystem.RemoveDevice(keys);
                InputSystem.settings.editorInputBehaviorInPlayMode = input;
                InputSystem.settings.backgroundBehavior = background;
            }
        }

        private static GridWorldSaveData CaptureFrames(GridWorld world) =>
            JsonUtility.FromJson<GridWorldSaveData>(JsonUtility.ToJson(GridWorldPersistence.CaptureForSceneReload(world)));
    }
}
